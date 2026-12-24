using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using WindowsInput;
using WindowsInput.Native;

namespace InventoryKamera
{
    public static class Navigation
	{
		private static NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

		// Reassigned on scan reset; exposed as a property rather than a
		// writable field. Only Navigation mutates it.
		internal static InputSimulator sim { get; set; } = new InputSimulator();
		private static Rect WindowSize;
		private static Rect WindowPosition;
		private static Size AspectRatio;
		private static IntPtr GameWindowHandle;
		public static bool IsNormal { get; private set; }

        private static double delay = 1;

		public static VirtualKeyCode escapeKey { get; set; } = VirtualKeyCode.ESCAPE;
		public static VirtualKeyCode characterKey { get; set; } = VirtualKeyCode.VK_C;
		public static VirtualKeyCode inventoryKey { get; set; } = VirtualKeyCode.VK_B;
		public static VirtualKeyCode slotOneKey { get; set; } = VirtualKeyCode.VK_1;

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool GetClientRect(IntPtr hWnd, ref Rect Rect);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool ClientToScreen(IntPtr hWnd, ref Rect Rect);

		public static void Initialize()
		{
			var executables = Properties.Settings.Default.Executables;
			foreach (var processName in executables)
			{
				Logger.Debug("Checking for {0}.exe", processName);
				if (InitializeProcess(processName, out IntPtr handle))
				{
					// Get area and position
					GameWindowHandle = handle;
					WindowPosition = new Rect();
					ClientToScreen(handle, ref WindowPosition);
					GetClientRect(handle, ref WindowSize);
					AspectRatio = new Size();
					
					try
					{
						AspectRatio = GetAspectRatio();
					}
					catch (DivideByZeroException)
					{
						throw new NotImplementedException("Genshin window could not be focused. Please make sure the game is visible.");
					}
					Logger.Debug("Found {0}.exe", processName);
					Logger.Debug("Window location ({0}x{1}): x={2}, y={3}", WindowSize.Width, WindowSize.Height, WindowPosition.Left, WindowPosition.Top);
					return;
				}
				Logger.Debug("Could not find {0}.exe", processName);
			}

			throw new InvalidOperationException("Cannot find Genshin Impact process");
		}

		public static void Reset()
		{
			WindowSize = new Rect();
			WindowPosition = new Rect();
			AspectRatio = new Size();
			GameWindowHandle = IntPtr.Zero;
			CharacterNavigation.EndScan();
			sim = new InputSimulator();
		}

		#region Window Capturing

		// A capture of a vanished or unavailable window (process closed, locked
		// screen, zero-sized client area) must surface as a clear, catchable
		// error instead of a raw GDI+/ArgumentException, so the scan can stop
		// cleanly with an understandable message.
		private static void ValidateWindowForCapture()
		{
			if (GetWidth() <= 0 || GetHeight() <= 0)
				throw new NotImplementedException($"Genshin's window is no longer available (size {GetWidth()}x{GetHeight()}). Please make sure the game window is visible and try again.");
		}

		public static Bitmap CaptureWindow(PixelFormat format = PixelFormat.Format24bppRgb)
		{
			ValidateWindowForCapture();
			try
			{
				Bitmap bmp = new Bitmap(GetWidth(), GetHeight(), format);
				using (Graphics gfxBmp = Graphics.FromImage(bmp))
				{
					gfxBmp.CopyFromScreen(GetPosition().Left, GetPosition().Top, 0, 0, bmp.Size);

					var uidRegion = new Rect(
						Left: (int)( 1070 / 1280.0 * bmp.Width ),
						Top: (int)( 695 / 720.0 * bmp.Height ),
						Right: bmp.Width,
						Bottom: bmp.Height);
					gfxBmp.FillRectangle(new SolidBrush(Color.Black), uidRegion);
				}
				return bmp;
			}
			catch (ThreadAbortException) { throw; }
			catch (Exception ex)
			{
				throw new NotImplementedException($"Could not capture the Genshin window. Please make sure the game window is visible and not on a locked screen, then try again. ({ex.Message})", ex);
			}
		}

		public static Bitmap CaptureRegion(Rect region, PixelFormat format = PixelFormat.Format24bppRgb)
		{
			ValidateWindowForCapture();
			try
			{
				Bitmap bmp = new Bitmap(region.Width, region.Height, format);
				using (Graphics gfxBmp = Graphics.FromImage(bmp))
				{
					gfxBmp.CopyFromScreen(GetPosition().Left + region.Left, GetPosition().Top + region.Top, 0, 0, bmp.Size);
				}
				return bmp;
			}
			catch (ThreadAbortException) { throw; }
			catch (Exception ex)
			{
				throw new NotImplementedException($"Could not capture a region of the Genshin window. Please make sure the game window is visible and not on a locked screen, then try again. ({ex.Message})", ex);
			}
		}

		public static Bitmap CaptureRegion(int x, int y, int width, int height, PixelFormat format = PixelFormat.Format24bppRgb)
		{
			return CaptureRegion(new Rectangle(x, y, width, height), format);
		}

		#endregion Window Capturing

		#region Image Displaying

		public static void DisplayBitmap(Bitmap bm, string text = "Image")
		{
			Form form = new Form();
			
			int padding = 5;

			form.StartPosition = FormStartPosition.Manual;
			form.Location = Screen.PrimaryScreen.WorkingArea.Location;
			form.Size = new Size(bm.Width + 5*padding, bm.Height + 10*padding);
			form.Text = text;
			form.BackColor = Color.Black;

			PictureBox pb = new PictureBox
			{
				Dock = DockStyle.Fill,
				Image = bm,
				Padding = new Padding(5),
				//Size = new Size(bm.Width + 2*padding, bm.Height + 2*padding),
			};

			form.Controls.Add(pb);
			Application.Run(form);
			
		}

		#endregion Image Displaying

		#region Game Menu Navigation

		public static void SelectWeaponInventory()
		{
			int buttonX = (int)(385 / 1280.0 * GetWidth());
			int buttonY = (int)(35  / 720.0 * GetHeight());
			SetCursor(buttonX, buttonY);
			Click();
			SystemWait(Speed.UI);
		}

		public static void SelectArtifactInventory()
		{
			int buttonX = (int)(448 / 1280.0 * GetWidth());
			int buttonY = (int)(31 / 720.0 * GetHeight());
			SetCursor(buttonX, buttonY);
			Click();
			SystemWait(Speed.UI);
		}

		public static void SelectCharacterDevelopmentInventory()
		{
			int buttonX = (int)(512 / 1280.0 * GetWidth());
			int buttonY = (int)(40  / 720.0 * GetHeight());
			SetCursor(buttonX, buttonY);
			Click();
			SystemWait(Speed.UI);
		}

		public static void SelectMaterialInventory()
		{
			int buttonX = (int)(636 / 1280.0 * GetWidth());
			int buttonY = (int)(30  / 720.0 * GetHeight());
			SetCursor(buttonX, buttonY);
			Click();
			SystemWait(Speed.UI);
		}

		public static void SelectCharacterAttributes()
		{
			CharacterNavigation.SelectPane(CharacterScreenState.Attributes, 170 / 1280.0,
				105 / CharacterReferenceHeight(), "selecting Attributes");
		}

		public static void SelectCharacterConstellation()
		{
			CharacterNavigation.SelectPane(CharacterScreenState.Constellation, 170 / 1280.0,
				245 / CharacterReferenceHeight(), "selecting Constellation");
		}

		public static void SelectCharacterTalents()
		{
			CharacterNavigation.SelectPane(CharacterScreenState.Talents, 135 / 1280.0,
				290 / CharacterReferenceHeight(), "selecting Talents");
		}

		public static void SelectNextCharacter()
		{
			bool wideHeight = GetAspectRatio() == new Size(8, 5);
			CharacterNavigation.NextCharacter(1230 / 1280.0,
				wideHeight ? 400 / 800.0 : 350 / 720.0, "advancing the character roster");
		}

		public static void CharacterScreen()
		{
			CharacterNavigation.OpenCharacterScreen("opening Character screen", !CharacterNavigation.IsActive);
		}

		private static double CharacterReferenceHeight()
		{
			return GetAspectRatio() == new Size(8, 5) ? 800.0 : 720.0;
		}

		// The inventory is entered through InventoryNavigation, which reads the screen first.
		public static void MainMenuScreen()
		{
			sim.Keyboard.KeyPress(escapeKey);
			SystemWait(Speed.UI);
			sim.Keyboard.KeyPress(escapeKey);
			SystemWait(Speed.UI);
		}

		#endregion Game Menu Navigation

		#region Window Size Accessing

		public static Size GetSize()
		{
			return WindowSize.Size;
		}

		public static Size GetAspectRatio()
		{
			if (!AspectRatio.IsEmpty) return AspectRatio;

			if (WindowSize.Width == 0) throw new DivideByZeroException("Genshin's window width cannot be 0");
			if (WindowSize.Height == 0) throw new DivideByZeroException("Genshin's window height cannot be 0");
			int x = WindowSize.Width/GCD(WindowSize.Width, WindowSize.Height);
			int y = WindowSize.Height/GCD(WindowSize.Width, WindowSize.Height);
			var size = new Size(x, y);
			
			IsNormal = size == new Size(16, 9);

			return size;
		}

		private static int GCD(int a, int b)
		{
			int r;
			while (b != 0)
			{
				r = a % b;
				a = b;
				b = r;
			}
			return a;
		}

		public static int GetWidth()
		{
			return WindowSize.Width;
		}

		public static int GetHeight()
		{
			return WindowSize.Height;
		}

		public static Rect GetPosition()
		{
			return WindowPosition;
		}

		#endregion Window Size Accessing

		#region Window Focusing

		[DllImport("user32.dll")]
		private static extern int SetForegroundWindow(IntPtr hwnd);

		[DllImport("user32.dll")]
		private static extern IntPtr GetForegroundWindow();

		[DllImport("user32.dll")]
		private static extern bool IsWindow(IntPtr hwnd);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maximum);

		[DllImport("user32.dll")]
		private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

		/// <summary>
		/// The window that is in front of the game, or null when the game itself has the focus.
		/// A capture is a copy of the screen, so such a window explains a frame that does not show the game.
		/// </summary>
		internal static string ForegroundWindowDescription()
		{
			IntPtr foreground = GetForegroundWindow();
			if (foreground == IntPtr.Zero || foreground == GameWindowHandle) return null;
			var title = new StringBuilder(120);
			GetWindowText(foreground, title, title.Capacity);
			uint processId;
			GetWindowThreadProcessId(foreground, out processId);
			string process = "unknown process";
			try
			{
				using (Process owner = Process.GetProcessById((int)processId)) process = owner.ProcessName;
			}
			catch (ThreadAbortException) { throw; }
			catch (Exception ex) { Logger.Debug(ex, "The process of the foreground window could not be named"); }
			return "\"" + title + "\" (" + process + ")";
		}

		internal static bool TryRefocusGame(out string reason)
		{
			reason = null;
			try
			{
				if (GameWindowHandle == IntPtr.Zero || !IsWindow(GameWindowHandle))
				{
					reason = "The initialized game window is unavailable.";
					return false;
				}
				if (GetForegroundWindow() != GameWindowHandle)
				{
					SetForegroundWindow(GameWindowHandle);
					Wait(80);
				}
				if (GetForegroundWindow() != GameWindowHandle)
				{
					reason = "Windows did not focus the game window.";
					return false;
				}
				var origin = new Rect();
				var client = new Rect();
				if (!ClientToScreen(GameWindowHandle, ref origin) || !GetClientRect(GameWindowHandle, ref client)
					|| client.Width <= 0 || client.Height <= 0)
				{
					reason = "The game client area could not be measured.";
					return false;
				}
				WindowPosition = origin;
				WindowSize = client;
				AspectRatio = new Size();
				GetAspectRatio();
				return true;
			}
			catch (ThreadAbortException) { throw; }
			catch (Exception ex) { reason = ex.Message; return false; }
		}

		[DllImport("user32.dll")]
		private static extern bool GetWindowPlacement(IntPtr hWnd, ref WindowPlacement lpwndpl);
		
		[DllImport("user32.dll")]
		private static extern bool SetWindowPlacement(IntPtr hWnd, ref WindowPlacement lpwndpl);
		
		private struct WindowPlacement
		{
			public int length;
			public int flags;
			public ShowWindowCommand showCmd;
			public Point ptMinPosition;
			public Point ptMaxPosition;
			public Rectangle rcNormalPosition;
		}
		
		private enum ShowWindowCommand
		{
			Hide = 0,
			ShowNormal = 1, ShowMinimized = 2, ShowMaximized = 3,
			Maximize = 3, ShowNormalNoActivate = 4, Show = 5,
			Minimize = 6, ShowMinNoActivate = 7, ShowNoActivate = 8,
			Restore = 9, ShowDefault = 10, ForceMinimized = 11
		};

		public static bool InitializeProcess(string processName, out IntPtr handle)
		{
			handle = IntPtr.Zero;
			// Get process
			using (Process genshin = Process.GetProcessesByName(processName).FirstOrDefault())
			{
				// check if the process is running
				if (genshin != null)
				{
					handle = genshin.MainWindowHandle;
					if (handle == IntPtr.Zero) return false;
					
					var windowPlacement = new WindowPlacement{length = Marshal.SizeOf(typeof(WindowPlacement))};
					GetWindowPlacement(handle, ref windowPlacement);

					// Check if minimized
					if (windowPlacement.showCmd == ShowWindowCommand.ShowMinimized)
					{
						windowPlacement.showCmd = ShowWindowCommand.ShowNormal;
						SetWindowPlacement(handle, ref windowPlacement);
					}

					// Bring game to front
					SetForegroundWindow(handle);
					return true;
				}
			}
			return false;
		}

		#endregion Window Focusing

		#region Mouse

		[DllImport("user32.dll", EntryPoint = "SetCursorPos")]
		private static extern bool SetCursorPosNative(int X, int Y);

		public static bool SetCursor(int X, int Y)
        {
			return SetCursorPosNative(GetPosition().Left + X, GetPosition().Top + Y);
		}

		public static bool SetCursor(Point point)
		{
			return SetCursor(point.X, point.Y);
		}

		public static void Click()
		{
			if (SystemInformation.MouseButtonsSwapped)
				sim.Mouse.RightButtonClick();
			else
				sim.Mouse.LeftButtonClick();
		}

		public static void Click(int x, int y)
		{
			SetCursor(x, y);
			Click();
		}

		public static void Click(Point point)
		{
			Click(point.X, point.Y);
		}

		public static void Scroll(Direction direction, int scrolls, int delay = 1)
        {
			Action Scroll;
            switch (direction)
            {
                case Direction.UP:
					Scroll = () => sim.Mouse.VerticalScroll(1);
					break;
                case Direction.DOWN:
					Scroll = () => sim.Mouse.VerticalScroll(-1);
                    break;
                case Direction.LEFT:
					Scroll = () => sim.Mouse.HorizontalScroll(-1);
                    break;
                case Direction.RIGHT:
					Scroll = () => sim.Mouse.HorizontalScroll(1);
                    break;
                default:
                    return;
            }
            for (int i = 0; i < scrolls; i++)
            {
				Scroll();
				Wait(delay);
            }
        }

		public enum Direction
        {
			UP = 0,
			DOWN = 1,
			LEFT = 2,
			RIGHT = 3,
        }

        #endregion Mouse

        #region Delays

        public static void SystemWait(Speed speed = Speed.Normal)
		{
			double value;
			switch (speed)
			{
				case Speed.Fastest:
					value = 10;
					break;

				case Speed.Faster:
					value = 75;
					break;

				case Speed.Fast:
					value = 100;
					break;

				case Speed.Normal:
					value = 500;
					break;

				case Speed.Slow:
					value = 750;
					break;

				case Speed.Slower:
					value = 1000;
					break;

				case Speed.Slowest:
					value = 2000;
					break;

				case Speed.CharacterUI:
					value = 2000;
					break;

				case Speed.ArtifactIgnore:
					value = 80;
					break;

				case Speed.UI:
					value = 2000;
					break;

				case Speed.SelectNextCharacter:
					value = 700;
					break;

				case Speed.InventoryScroll:
					value = 10;
					break;

				case Speed.SelectNextInventoryItem:
					value = 200;
					break;

				default:
					value = 1000;
					break;
			}
			value *= delay;

			Wait(((int)value));
		}

		public static void SystemWait(float ms)
        {
			Wait((int)(ms * delay));
        }

		public static void Wait(int ms = 1000)
		{
			Thread.Sleep(ms);
		}

		public static void SetDelay(double _delay)
		{
			delay = _delay;
		}

		public static double GetDelay()
		{
			return delay;
		}

        internal static void ClearArtifactFilters()
        {
            var x = (IsNormal ? 0.0875 : 0.0868) * GetWidth();
			var y = (IsNormal ? 0.9389 : 0.9444) * GetHeight();

			for (var i = 0; i < 2; ++i)
			{
				Click((int)x, (int)y);
				SystemWait(Speed.Normal);
			}
			sim.Keyboard.KeyPress(escapeKey);
			SystemWait(Speed.Fast);
        }

        public enum Speed
		{
			Slowest,
			Slower,
			Slow,
			Normal,
			Fast,
			Faster,
			Fastest,
			UI,
			ArtifactIgnore,
			SelectNextCharacter,
			SelectNextInventoryItem,
			InventoryScroll,
			CharacterUI,
		}

		#endregion Delays
	}
}
