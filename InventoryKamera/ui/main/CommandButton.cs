using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace InventoryKamera.ui
{
    /// <summary>The shape drawn before the name of a command.</summary>
    internal sealed class Emblem
    {
        public Emblem(IconKind kind, int size, Color color)
        {
            Kind = kind;
            Size = size;
            Color = color;
        }

        public IconKind Kind { get; }

        /// <summary>The height of the shape, in pixels.</summary>
        public int Size { get; }

        public Color Color { get; set; }

        /// <summary>
        /// How much room a command keeps on the left of its name for a shape of a given size:
        /// the strokes of the shape begin near the left edge, and the name begins a little
        /// after they end. The same for every shape, wide or narrow.
        /// </summary>
        public static int RoomBefore(IconKind kind, int size)
        {
            return UiScale.Px(8) + (int)Math.Ceiling(Strokes(kind, size).Width) + UiScale.Px(7);
        }

        /// <summary>Where the strokes of a shape of a given size fall when its box is at the origin.</summary>
        internal static RectangleF Strokes(IconKind kind, int size)
        {
            return Glyph.Ink(kind, new RectangleF(0, 0, size, size));
        }
    }

    /// <summary>
    /// How a command is drawn: a flat face with a thin frame, a shape and its name. Commands
    /// are drawn from here in full rather than left to their controls. Given a picture and a
    /// text, a button and a box of this kind each place them by a rule of their own, which
    /// follows neither the room kept for them nor the other of the two.
    /// </summary>
    internal static class CommandFace
    {
        public static readonly Color HoverColor = Color.FromArgb(240, 244, 249);
        public static readonly Color PressedColor = Color.FromArgb(214, 232, 249);
        private static readonly Color FrameColor = Color.FromArgb(205, 209, 216);
        private static readonly Color HoverFrameColor = Color.FromArgb(174, 188, 206);
        private static readonly Color FocusColor = Color.FromArgb(15, 108, 189);

        /// <summary>Where the pointer is in relation to a command: what its face shows of it.</summary>
        public sealed class State
        {
            public bool Hover;
            public bool Held;
        }

        /// <summary>
        /// The styles of a control that draws itself in full and nothing else: a command asks
        /// for them in its own constructor, as a control alone can.
        /// </summary>
        public const ControlStyles DrawnHere = ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw;

        /// <summary>
        /// Has a control drawn again whenever what its face shows changes.
        /// </summary>
        public static void Prepare(ButtonBase control, State state)
        {
            control.FlatStyle = FlatStyle.Flat;
            control.BackColor = Color.White;
            control.MouseEnter += (sender, args) => { state.Hover = true; control.Invalidate(); };
            control.MouseLeave += (sender, args) => { state.Hover = false; state.Held = false; control.Invalidate(); };
            control.MouseDown += (sender, args) => { if (args.Button == MouseButtons.Left) { state.Held = true; control.Invalidate(); } };
            control.MouseUp += (sender, args) => { if (args.Button == MouseButtons.Left) { state.Held = false; control.Invalidate(); } };
            control.GotFocus += (sender, args) => control.Invalidate();
            control.LostFocus += (sender, args) => control.Invalidate();
            // The focus is marked after the keyboard and not after the pointer, with no event of its own for that.
            control.ChangeUICues += (sender, args) => control.Invalidate();
        }

        /// <summary>
        /// Draws a command. One that is on, or held down, is shown pressed. The focus is marked
        /// only when the control says the keyboard, not the pointer, brought it.
        /// </summary>
        public static void Paint(ButtonBase control, PaintEventArgs e, Emblem shape, bool on, State state, bool keyboard)
        {
            var g = e.Graphics;
            var face = control.ClientRectangle;
            bool pressed = on || state.Held;
            bool focused = control.Focused && keyboard;
            // The corners are round, as the corners of the filter box are. Outside them is the ground of the bar.
            g.Clear(control.Parent == null ? control.BackColor : control.Parent.BackColor);
            DrawFace(g, face, pressed, focused, state, control);
            DrawName(g, control);
            if (shape == null) return;
            DrawShape(g, control, shape);

            if (focused)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(face, -UiScale.Px(4), -UiScale.Px(4)), control.ForeColor,
                    FaceColor(pressed, state, control));
        }

        // The face, drawn smooth: a flat fill and the thin frame about it.
        private static void DrawFace(Graphics g, Rectangle face, bool pressed, bool focused, State state, ButtonBase control)
        {
            Color frame;
            if (focused) frame = FocusColor;
            else if (state.Hover) frame = HoverFrameColor;
            else frame = FrameColor;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var way = FilterBox.RoundRect(new Rectangle(0, 0, face.Width - 1, face.Height - 1), UiScale.Px(3)))
            {
                using (var fill = new SolidBrush(FaceColor(pressed, state, control))) g.FillPath(fill, way);
                using (var pen = new Pen(frame)) g.DrawPath(pen, way);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        // The name comes after the room kept for the shape, as high as the middle of the control.
        private static void DrawName(Graphics g, ButtonBase control)
        {
            var room = new Rectangle(control.Padding.Left, 0, Math.Max(0, control.Width - control.Padding.Horizontal), control.Height);
            TextRenderer.DrawText(g, control.Text, control.Font, room, control.ForeColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        // The strokes of the shape are centred on the control as its letters are, and begin
        // at a set distance from its left edge: the box is moved to where they do, so that
        // every shape stands the same way, wide or narrow, tall or squat.
        private static void DrawShape(Graphics g, ButtonBase control, Emblem shape)
        {
            var place = new RectangleF(0, 0, shape.Size, shape.Size);
            RectangleF strokes = Glyph.Ink(shape.Kind, place);
            place.X = (float)Math.Round(UiScale.Px(8) - strokes.Left);
            place.Y = (float)Math.Round((control.Height - strokes.Height) / 2f - strokes.Top);
            Glyph.Draw(g, shape.Kind, place, shape.Color);
        }

        // The colour of the face of a command: pressed while it is on or held down, hovered
        // under the pointer, and at rest otherwise.
        private static Color FaceColor(bool pressed, State state, ButtonBase control)
        {
            if (pressed) return PressedColor;
            if (state.Hover) return HoverColor;
            return control.BackColor;
        }
    }

    /// <summary>A command: a shape, its name, and a face that answers the pointer.</summary>
    internal sealed class CommandButton : Button
    {
        private readonly CommandFace.State state = new CommandFace.State();

        public CommandButton()
        {
            SetStyle(CommandFace.DrawnHere, true);
            CommandFace.Prepare(this, state);
        }

        public Emblem Shape { get; set; }

        protected override void OnPaint(PaintEventArgs pevent) => CommandFace.Paint(this, pevent, Shape, false, state, ShowFocusCues);
    }

    /// <summary>
    /// A command that stays pressed while it is on, such as a box that shows a group.
    /// </summary>
    internal sealed class CommandBox : CheckBox
    {
        private readonly CommandFace.State state = new CommandFace.State();

        public CommandBox()
        {
            SetStyle(CommandFace.DrawnHere, true);
            Appearance = Appearance.Button;
            CommandFace.Prepare(this, state);
        }

        public Emblem Shape { get; set; }

        protected override void OnPaint(PaintEventArgs pevent) => CommandFace.Paint(this, pevent, Shape, Checked, state, ShowFocusCues);

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            Invalidate();
        }
    }
}
