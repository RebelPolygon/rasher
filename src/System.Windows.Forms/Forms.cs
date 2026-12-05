using System.ComponentModel;
using Microsoft.Xna.Framework;
using Rasher;

namespace System.Windows.Forms
{
	public enum FormBorderStyle
	{
		None = 0,
		FixedSingle = 1,
		Fixed3D = 2,
		FixedDialog = 3,
		Sizable = 4,
		FixedToolWindow = 5,
		SizableToolWindow = 6,
	}

	public enum CloseReason
	{
		None = 0,
		WindowsShutDown = 1,
		MdiFormClosing = 2,
		UserClosing = 3,
		TaskManagerClosing = 4,
		FormOwnerClosing = 5,
		ApplicationExitCall = 6,
	}

	public class FormClosingEventArgs : CancelEventArgs
	{
		public FormClosingEventArgs(CloseReason closeReason, bool cancel) : base(cancel)
		{
			CloseReason = closeReason;
		}

		public CloseReason CloseReason { get; }
	}

	public delegate void FormClosingEventHandler(object sender, FormClosingEventArgs e);

	public class Control
	{
		static Form form;

		/// <summary>
		/// The game only ever calls this with Game.Window.Handle and casts the result to Form,
		/// so hand back one Form bound to the running FNA game.
		/// </summary>
		public static Control FromHandle(IntPtr handle)
		{
			if (form == null)
				form = new Form(Hooks.Game);
			return form;
		}
	}

	public class Form : Control
	{
		readonly Game game;
		FormBorderStyle borderStyle = FormBorderStyle.Sizable;
		FormClosingEventHandler closing;
		bool raised;

		internal Form(Game game)
		{
			this.game = game;
			if (game != null)
				game.Exiting += OnGameExiting;
		}

		public FormBorderStyle FormBorderStyle
		{
			get => borderStyle;
			set
			{
				borderStyle = value;
				if (game?.Window != null)
					game.Window.IsBorderlessEXT = value == FormBorderStyle.None;
			}
		}

		/// <summary>Raised once when FNA reports the game is exiting (window closed, Alt+F4, Game.Exit).</summary>
		public event FormClosingEventHandler FormClosing
		{
			add => closing += value;
			remove => closing -= value;
		}

		void OnGameExiting(object sender, EventArgs e)
		{
			if (raised)
				return;
			raised = true;
			try
			{
				closing?.Invoke(this, new FormClosingEventArgs(CloseReason.UserClosing, false));
			}
			catch (Exception ex)
			{
				Hooks.Log("FormClosing handler threw: " + ex);
			}
		}
	}
}
