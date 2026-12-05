/*
 * librashervideo: a tiny decode-only wrapper over a minimal, statically linked FFmpeg
 * (ASF demuxer + WMV/WMA decoders), so Blood and Bacon's original .wmv files play natively.
 *
 * The managed side never touches FFmpeg structs: this file is compiled against the pinned
 * FFmpeg headers and exposes a flat API. Video comes out as RGBA, audio as interleaved float.
 *
 * Part of Rasher, MIT licensed. FFmpeg is LGPL-2.1+; see licenses/FFmpeg.LICENSE.
 */
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/avutil.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#define API __attribute__((visibility("default")))

enum { RV_EOF = 0, RV_VIDEO = 1, RV_AUDIO = 2, RV_ERROR = -1 };

typedef struct rv
{
	AVFormatContext *fmt;
	AVCodecContext *vdec, *adec;
	int vidx, aidx;
	AVPacket *pkt;
	AVFrame *frame;
	int flushed; /* end of file reached, decoders told to drain */
	int vdone, adone;
} rv;

static AVCodecContext *open_decoder(AVFormatContext *fmt, int idx)
{
	if (idx < 0)
		return NULL;
	AVStream *st = fmt->streams[idx];
	const AVCodec *codec = avcodec_find_decoder(st->codecpar->codec_id);
	if (!codec)
		return NULL;
	AVCodecContext *ctx = avcodec_alloc_context3(codec);
	if (!ctx)
		return NULL;
	if (avcodec_parameters_to_context(ctx, st->codecpar) < 0 || avcodec_open2(ctx, codec, NULL) < 0)
	{
		avcodec_free_context(&ctx);
		return NULL;
	}
	ctx->pkt_timebase = st->time_base;
	return ctx;
}

API void rv_close(rv *v)
{
	if (!v)
		return;
	avcodec_free_context(&v->vdec);
	avcodec_free_context(&v->adec);
	av_packet_free(&v->pkt);
	av_frame_free(&v->frame);
	avformat_close_input(&v->fmt);
	free(v);
}

API rv *rv_open(const char *path)
{
	av_log_set_level(AV_LOG_ERROR);
	rv *v = calloc(1, sizeof(rv));
	if (!v)
		return NULL;
	v->vidx = v->aidx = -1;
	if (avformat_open_input(&v->fmt, path, NULL, NULL) < 0 || avformat_find_stream_info(v->fmt, NULL) < 0)
		goto fail;
	v->vidx = av_find_best_stream(v->fmt, AVMEDIA_TYPE_VIDEO, -1, -1, NULL, 0);
	v->aidx = av_find_best_stream(v->fmt, AVMEDIA_TYPE_AUDIO, -1, -1, NULL, 0);
	v->vdec = open_decoder(v->fmt, v->vidx);
	if (!v->vdec)
		goto fail;
	v->adec = open_decoder(v->fmt, v->aidx);
	if (!v->adec)
		v->aidx = -1;
	v->pkt = av_packet_alloc();
	v->frame = av_frame_alloc();
	if (!v->pkt || !v->frame)
		goto fail;
	v->adone = v->aidx < 0;
	return v;
fail:
	rv_close(v);
	return NULL;
}

API void rv_info(rv *v, int *width, int *height, double *fps, double *duration, int *sampleRate, int *channels)
{
	AVStream *vs = v->fmt->streams[v->vidx];
	AVRational r = vs->avg_frame_rate.num ? vs->avg_frame_rate : vs->r_frame_rate;
	*width = v->vdec->width;
	*height = v->vdec->height;
	*fps = r.num && r.den ? av_q2d(r) : 30.0;
	*duration = v->fmt->duration > 0 ? v->fmt->duration / (double) AV_TIME_BASE : 0.0;
	*sampleRate = v->adec ? v->adec->sample_rate : 0;
	*channels = v->adec ? v->adec->ch_layout.nb_channels : 0;
}

static double frame_seconds(rv *v, int idx, AVFrame *f)
{
	int64_t ts = f->best_effort_timestamp;
	if (ts == AV_NOPTS_VALUE)
		ts = f->pts;
	if (ts == AV_NOPTS_VALUE)
		return -1.0;
	return ts * av_q2d(v->fmt->streams[idx]->time_base);
}

static inline uint8_t clamp8(int x)
{
	return x < 0 ? 0 : x > 255 ? 255 : (uint8_t) x;
}

/* BT.601 limited range, which is what WMV3 uses. */
static void yuv420_to_rgba(AVFrame *f, uint8_t *dst, int w, int h)
{
	for (int y = 0; y < h; y++)
	{
		const uint8_t *py = f->data[0] + y * f->linesize[0];
		const uint8_t *pu = f->data[1] + (y >> 1) * f->linesize[1];
		const uint8_t *pv = f->data[2] + (y >> 1) * f->linesize[2];
		uint8_t *o = dst + (size_t) y * w * 4;
		for (int x = 0; x < w; x++)
		{
			int c = 298 * (py[x] - 16);
			int d = pu[x >> 1] - 128;
			int e = pv[x >> 1] - 128;
			o[0] = clamp8((c + 409 * e + 128) >> 8);
			o[1] = clamp8((c - 100 * d - 208 * e + 128) >> 8);
			o[2] = clamp8((c + 516 * d + 128) >> 8);
			o[3] = 255;
			o += 4;
		}
	}
}

/* Interleaves up to `cap` floats; returns sample frames written. */
static int audio_to_float(AVFrame *f, float *dst, int cap)
{
	int ch = f->ch_layout.nb_channels;
	int n = f->nb_samples;
	if (ch <= 0)
		return 0;
	if (n * ch > cap)
		n = cap / ch;
	switch (f->format)
	{
	case AV_SAMPLE_FMT_FLTP:
		for (int i = 0; i < n; i++)
			for (int c = 0; c < ch; c++)
				dst[i * ch + c] = ((const float *) f->extended_data[c])[i];
		break;
	case AV_SAMPLE_FMT_FLT:
		memcpy(dst, f->extended_data[0], (size_t) n * ch * sizeof(float));
		break;
	case AV_SAMPLE_FMT_S16P:
		for (int i = 0; i < n; i++)
			for (int c = 0; c < ch; c++)
				dst[i * ch + c] = ((const int16_t *) f->extended_data[c])[i] / 32768.0f;
		break;
	case AV_SAMPLE_FMT_S16:
		for (int i = 0; i < n * ch; i++)
			dst[i] = ((const int16_t *) f->extended_data[0])[i] / 32768.0f;
		break;
	default:
		return 0;
	}
	return n;
}

/*
 * Produces the next decoded item, in stream order.
 *   RV_VIDEO: `rgba` (width*height*4 bytes) holds the frame, *pts its time in seconds.
 *   RV_AUDIO: `audio` holds *audioFrames interleaved float sample frames, *pts their start.
 *   RV_EOF:   everything has been decoded.
 */
API int rv_next(rv *v, uint8_t *rgba, float *audio, int audioCap, int *audioFrames, double *pts)
{
	*audioFrames = 0;
	*pts = -1.0;
	for (;;)
	{
		int r = avcodec_receive_frame(v->vdec, v->frame);
		if (r == 0)
		{
			*pts = frame_seconds(v, v->vidx, v->frame);
			if (v->frame->format == AV_PIX_FMT_YUV420P || v->frame->format == AV_PIX_FMT_YUVJ420P)
				yuv420_to_rgba(v->frame, rgba, v->vdec->width, v->vdec->height);
			av_frame_unref(v->frame);
			return RV_VIDEO;
		}
		if (r == AVERROR_EOF)
			v->vdone = 1;

		if (v->adec)
		{
			r = avcodec_receive_frame(v->adec, v->frame);
			if (r == 0)
			{
				*pts = frame_seconds(v, v->aidx, v->frame);
				*audioFrames = audio_to_float(v->frame, audio, audioCap);
				av_frame_unref(v->frame);
				return RV_AUDIO;
			}
			if (r == AVERROR_EOF)
				v->adone = 1;
		}

		if (v->flushed)
		{
			if (v->vdone && v->adone)
				return RV_EOF;
			continue;
		}

		r = av_read_frame(v->fmt, v->pkt);
		if (r < 0)
		{
			/* End of file: drain both decoders. */
			avcodec_send_packet(v->vdec, NULL);
			if (v->adec)
				avcodec_send_packet(v->adec, NULL);
			v->flushed = 1;
			continue;
		}
		if (v->pkt->stream_index == v->vidx)
			avcodec_send_packet(v->vdec, v->pkt);
		else if (v->adec && v->pkt->stream_index == v->aidx)
			avcodec_send_packet(v->adec, v->pkt);
		av_packet_unref(v->pkt);
	}
}

API int rv_rewind(rv *v)
{
	if (av_seek_frame(v->fmt, -1, 0, AVSEEK_FLAG_BACKWARD) < 0)
		return -1;
	avcodec_flush_buffers(v->vdec);
	if (v->adec)
		avcodec_flush_buffers(v->adec);
	v->flushed = 0;
	v->vdone = 0;
	v->adone = v->aidx < 0;
	return 0;
}
