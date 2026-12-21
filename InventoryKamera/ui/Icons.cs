using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace InventoryKamera.ui
{
    /// <summary>The shapes drawn beside the lines and on the commands. Font Awesome Free.</summary>
    internal enum IconKind
    {
        None,
        User,
        UserGroup,
        Khanda,
        HatWizard,
        Gem,
        Book,
        Trophy,
        Award,
        Folder,
        FolderOpen,
        Lock,
        Warning,
        Search,
        Copy,
        AnglesDown,
        AnglesUp,
        ChevronDown,
        ChevronRight,
        TableList,
        Xmark,
        Star,
        Fire,
        Droplet,
        Leaf,
        Bolt,
        Wind,
        Snowflake,
        Mountain,
        CircleCheck
    }

    /// <summary>
    /// Draws the shapes as outlines rather than as a font, so that they are sharp at any
    /// size and need no font file beside the program.
    /// </summary>
    internal static class Glyph
    {
        private static readonly Dictionary<IconKind, GraphicsPath> Paths = new Dictionary<IconKind, GraphicsPath>();
        private static readonly Dictionary<int, GraphicsPath> StarRows = new Dictionary<int, GraphicsPath>();

        // The star's own proportions, and the room between two of them, in heights of a star.
        private const float StarAspect = 576f / 512f;
        private const float StarGap = 0.16f;

        /// <summary>Fills a shape, as large as fits the box and centered in it.</summary>
        public static void Draw(Graphics g, IconKind kind, RectangleF box, Color color)
        {
            IconShapes.Shape shape;
            GraphicsPath path = PathOf(kind);
            if (path == null || !IconShapes.TryGet(kind, out shape)) return;
            var state = g.Save();
            float scale = Math.Min(box.Width / shape.Width, box.Height / shape.Height);
            g.TranslateTransform(box.X + (box.Width - shape.Width * scale) / 2f, box.Y + (box.Height - shape.Height * scale) / 2f);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
            g.Restore(state);
        }

        /// <summary>Where the strokes of a shape fall when it is drawn in a box.</summary>
        internal static RectangleF Ink(IconKind kind, RectangleF box)
        {
            IconShapes.Shape shape;
            GraphicsPath path = PathOf(kind);
            if (path == null || !IconShapes.TryGet(kind, out shape)) return RectangleF.Empty;
            float scale = Math.Min(box.Width / shape.Width, box.Height / shape.Height);
            RectangleF strokes = path.GetBounds();
            return new RectangleF(box.X + (box.Width - shape.Width * scale) / 2f + strokes.X * scale,
                box.Y + (box.Height - shape.Height * scale) / 2f + strokes.Y * scale, strokes.Width * scale, strokes.Height * scale);
        }

        private static readonly Dictionary<string, Bitmap> Pictures = new Dictionary<string, Bitmap>();

        /// <summary>
        /// A shape of its own on a clear ground, for the picture of a label. The same picture
        /// is handed out again for the same ask, so it is not to be disposed.
        /// </summary>
        public static Bitmap Bitmap(IconKind kind, int size, Color color)
        {
            var ask = ((int)kind).ToString(CultureInfo.InvariantCulture) + "|" + size.ToString(CultureInfo.InvariantCulture) + "|" +
                color.ToArgb().ToString(CultureInfo.InvariantCulture);
            lock (Pictures)
            {
                Bitmap bitmap;
                if (!Pictures.TryGetValue(ask, out bitmap))
                {
                    bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bitmap)) Draw(g, kind, new RectangleF(0, 0, size, size), color);
                    Pictures[ask] = bitmap;
                }
                return bitmap;
            }
        }

        /// <summary>How wide a row of stars is.</summary>
        public static float StarsWidth(int count, float height)
        {
            return count <= 0 ? 0 : (count * StarAspect + (count - 1) * StarGap) * height;
        }

        /// <summary>The star marks of a rarity, drawn side by side in one go.</summary>
        public static void DrawStars(Graphics g, int count, float x, float middle, float height, Color color)
        {
            if (count <= 0) return;
            GraphicsPath row;
            lock (StarRows)
            {
                if (!StarRows.TryGetValue(count, out row))
                {
                    row = new GraphicsPath(FillMode.Winding);
                    GraphicsPath star = PathOf(IconKind.Star);
                    for (int i = 0; i < count; i++)
                    {
                        // The star at a height of one, then moved along the row.
                        var place = new Matrix();
                        place.Scale(1f / 512f, 1f / 512f, MatrixOrder.Append);
                        place.Translate(i * (StarAspect + StarGap), 0, MatrixOrder.Append);
                        var copy = (GraphicsPath)star.Clone();
                        copy.Transform(place);
                        row.AddPath(copy, false);
                    }
                    StarRows[count] = row;
                }
            }
            var state = g.Save();
            g.TranslateTransform(x, middle - height / 2f);
            g.ScaleTransform(height, height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(color)) g.FillPath(brush, row);
            g.Restore(state);
        }

        private static GraphicsPath PathOf(IconKind kind)
        {
            lock (Paths)
            {
                GraphicsPath path;
                if (Paths.TryGetValue(kind, out path)) return path;
                IconShapes.Shape shape;
                if (!IconShapes.TryGet(kind, out shape)) return null;
                path = Outline.Read(shape.Outline);
                Paths[kind] = path;
                return path;
            }
        }
    }

    /// <summary>
    /// Reads the outline of a shape as Font Awesome writes it: the commands M L H V C S Q T A Z,
    /// in either case, each repeated for as long as numbers follow it.
    /// </summary>
    internal static class Outline
    {
        // Two points less than a thousandth of the box apart are the same point: the outlines
        // give their places to two decimals at most. An arc that ends where it begins is left out.
        private const float SamePoint = 0.001f;

        public static GraphicsPath Read(string text)
        {
            var path = new GraphicsPath(FillMode.Winding);
            var reader = new Reader(text);
            // Where the pen is, where the figure it is drawing began, and the last guide point
            // that a smooth curve reflects.
            float x = 0, y = 0, startX = 0, startY = 0, guideX = 0, guideY = 0;
            char previous = ' ';
            while (reader.StartsCommand())
            {
                char letter = reader.Letter();
                bool relative = char.IsLower(letter);
                char kind = char.ToUpperInvariant(letter);
                bool first = true;
                while (true)
                {
                    // After a move, every further pair is a line to.
                    char step = kind == 'M' && !first ? 'L' : kind;
                    float px, py, qx, qy, endX, endY;
                    switch (step)
                    {
                        case 'M':
                            reader.Point(out px, out py);
                            x = startX = relative ? x + px : px;
                            y = startY = relative ? y + py : py;
                            path.StartFigure();
                            break;
                        case 'L':
                            reader.Point(out px, out py);
                            qx = relative ? x + px : px;
                            qy = relative ? y + py : py;
                            path.AddLine(x, y, qx, qy);
                            x = qx;
                            y = qy;
                            break;
                        case 'H':
                            px = reader.Number();
                            qx = relative ? x + px : px;
                            path.AddLine(x, y, qx, y);
                            x = qx;
                            break;
                        case 'V':
                            py = reader.Number();
                            qy = relative ? y + py : py;
                            path.AddLine(x, y, x, qy);
                            y = qy;
                            break;
                        case 'C':
                            reader.Point(out px, out py);
                            reader.Point(out qx, out qy);
                            reader.Point(out endX, out endY);
                            endX = relative ? x + endX : endX;
                            endY = relative ? y + endY : endY;
                            qx = relative ? x + qx : qx;
                            qy = relative ? y + qy : qy;
                            path.AddBezier(x, y, relative ? x + px : px, relative ? y + py : py, qx, qy, endX, endY);
                            guideX = qx;
                            guideY = qy;
                            x = endX;
                            y = endY;
                            break;
                        case 'S':
                            // The first guide is the last one, mirrored.
                            reader.Point(out qx, out qy);
                            reader.Point(out endX, out endY);
                            endX = relative ? x + endX : endX;
                            endY = relative ? y + endY : endY;
                            bool smooth = previous == 'C' || previous == 'S';
                            px = smooth ? 2 * x - guideX : x;
                            py = smooth ? 2 * y - guideY : y;
                            qx = relative ? x + qx : qx;
                            qy = relative ? y + qy : qy;
                            path.AddBezier(x, y, px, py, qx, qy, endX, endY);
                            guideX = qx;
                            guideY = qy;
                            x = endX;
                            y = endY;
                            break;
                        case 'Q':
                        case 'T':
                            if (step == 'Q') reader.Point(out px, out py);
                            else
                            {
                                // The guide is the last one, mirrored.
                                bool bent = previous == 'Q' || previous == 'T';
                                px = bent ? 2 * x - guideX : x;
                                py = bent ? 2 * y - guideY : y;
                            }
                            reader.Point(out endX, out endY);
                            endX = relative ? x + endX : endX;
                            endY = relative ? y + endY : endY;
                            qx = relative ? x + px : px;
                            qy = relative ? y + py : py;
                            // A bend with one guide is drawn as a curve with two, a third of the way in.
                            path.AddBezier(x, y, x + (qx - x) * 2 / 3, y + (qy - y) * 2 / 3, endX + (qx - endX) * 2 / 3, endY + (qy - endY) * 2 / 3, endX, endY);
                            guideX = qx;
                            guideY = qy;
                            x = endX;
                            y = endY;
                            break;
                        case 'A':
                            float radiusX = reader.Number(), radiusY = reader.Number(), turn = reader.Number();
                            bool large = reader.Flag(), clockwise = reader.Flag();
                            reader.Point(out endX, out endY);
                            endX = relative ? x + endX : endX;
                            endY = relative ? y + endY : endY;
                            Arc(path, x, y, radiusX, radiusY, turn, large, clockwise, endX, endY);
                            x = endX;
                            y = endY;
                            break;
                        default:
                            // Z: the figure is closed, and the one after it starts where it began.
                            path.CloseFigure();
                            x = startX;
                            y = startY;
                            break;
                    }
                    previous = step;
                    first = false;
                    // A number repeats the command; a letter is the next one.
                    if (kind == 'Z' || !reader.StartsNumber()) break;
                }
            }
            // Font Awesome draws the winding way, where a shape inside another is a hole.
            path.FillMode = FillMode.Winding;
            return path;
        }

        // A piece of an ellipse, drawn as curves of a quarter turn at the most. It is worked out
        // from where it begins and ends the way the SVG specification does.
        private static void Arc(GraphicsPath path, float fromX, float fromY, float radiusX, float radiusY, float turn, bool large, bool clockwise,
            float toX, float toY)
        {
            if (Math.Abs(fromX - toX) < SamePoint && Math.Abs(fromY - toY) < SamePoint) return;
            radiusX = Math.Abs(radiusX);
            radiusY = Math.Abs(radiusY);
            // A radius of nothing is a straight line.
            if (radiusX == 0 || radiusY == 0)
            {
                path.AddLine(fromX, fromY, toX, toY);
                return;
            }
            double angle = turn * Math.PI / 180;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            // Half the way there, turned to the ellipse's own axes.
            double halfX = (fromX - toX) / 2, halfY = (fromY - toY) / 2;
            double ownX = cos * halfX + sin * halfY, ownY = -sin * halfX + cos * halfY;
            double squaredX = radiusX * radiusX, squaredY = radiusY * radiusY;
            double spread = ownX * ownX / squaredX + ownY * ownY / squaredY;
            // Too far for the radii: they grow until they reach.
            if (spread > 1)
            {
                double grow = Math.Sqrt(spread);
                radiusX *= (float)grow;
                radiusY *= (float)grow;
                squaredX = radiusX * radiusX;
                squaredY = radiusY * radiusY;
            }
            double numerator = squaredX * squaredY - squaredX * ownY * ownY - squaredY * ownX * ownX;
            double denominator = squaredX * ownY * ownY + squaredY * ownX * ownX;
            double centerFactor = numerator <= 0 || denominator == 0 ? 0 : Math.Sqrt(numerator / denominator);
            // The two centers there could be are told apart by the flags.
            if (large == clockwise) centerFactor = -centerFactor;
            double centerOwnX = centerFactor * radiusX * ownY / radiusY;
            double centerOwnY = -centerFactor * radiusY * ownX / radiusX;
            double centerX = cos * centerOwnX - sin * centerOwnY + (fromX + toX) / 2;
            double centerY = sin * centerOwnX + cos * centerOwnY + (fromY + toY) / 2;
            double start = Math.Atan2((ownY - centerOwnY) / radiusY, (ownX - centerOwnX) / radiusX);
            double end = Math.Atan2((-ownY - centerOwnY) / radiusY, (-ownX - centerOwnX) / radiusX);
            double sweep = end - start;
            if (!clockwise && sweep > 0) sweep -= 2 * Math.PI;
            else if (clockwise && sweep < 0) sweep += 2 * Math.PI;
            int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) - 1e-9));
            double piece = sweep / pieces;
            // How far a curve's guides leave the ends, for a piece of this turn.
            double handle = 4.0 / 3.0 * Math.Tan(piece / 4);
            for (int i = 0; i < pieces; i++)
            {
                double at = start + i * piece, until = at + piece;
                double firstX = centerX + radiusX * Math.Cos(at), firstY = centerY + radiusY * Math.Sin(at);
                double lastX = centerX + radiusX * Math.Cos(until), lastY = centerY + radiusY * Math.Sin(until);
                // The guides run along the ellipse at each end.
                double leadX = firstX - radiusX * Math.Sin(at) * handle, leadY = firstY + radiusY * Math.Cos(at) * handle;
                double lateX = lastX + radiusX * Math.Sin(until) * handle, lateY = lastY - radiusY * Math.Cos(until) * handle;
                // Turned back from the ellipse's own axes.
                Turn(ref leadX, ref leadY, centerX, centerY, cos, sin);
                Turn(ref lateX, ref lateY, centerX, centerY, cos, sin);
                Turn(ref firstX, ref firstY, centerX, centerY, cos, sin);
                Turn(ref lastX, ref lastY, centerX, centerY, cos, sin);
                path.AddBezier((float)firstX, (float)firstY, (float)leadX, (float)leadY, (float)lateX, (float)lateY, (float)lastX, (float)lastY);
            }
        }

        private static void Turn(ref double x, ref double y, double centerX, double centerY, double cos, double sin)
        {
            double awayX = x - centerX, awayY = y - centerY;
            x = centerX + cos * awayX - sin * awayY;
            y = centerY + sin * awayX + cos * awayY;
        }

        // Goes through the text of an outline: a letter, then the numbers that belong to it.
        private struct Reader
        {
            private readonly string text;
            private int at;

            public Reader(string text)
            {
                this.text = text;
                at = 0;
            }

            private void Skip()
            {
                while (at < text.Length && (char.IsWhiteSpace(text[at]) || text[at] == ',')) at++;
            }

            /// <summary>Whether a command follows: a letter, after the room in between.</summary>
            public bool StartsCommand()
            {
                Skip();
                return at < text.Length && char.IsLetter(text[at]);
            }

            /// <summary>Whether a number follows, which repeats the command before it.</summary>
            public bool StartsNumber()
            {
                Skip();
                return at < text.Length && (char.IsDigit(text[at]) || text[at] == '-' || text[at] == '+' || text[at] == '.');
            }

            public char Letter()
            {
                Skip();
                return text[at++];
            }

            public float Number()
            {
                Skip();
                int start = at;
                if (at < text.Length && (text[at] == '-' || text[at] == '+')) at++;
                while (at < text.Length && (char.IsDigit(text[at]) || text[at] == '.')) at++;
                return float.Parse(text.Substring(start, at - start), CultureInfo.InvariantCulture);
            }

            // The flags of an arc are one digit each, and may stand without room between them.
            public bool Flag()
            {
                Skip();
                return text[at++] == '1';
            }

            public void Point(out float x, out float y)
            {
                x = Number();
                y = Number();
            }
        }
    }
}
