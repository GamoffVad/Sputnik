using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using static Sputnik.StickyNoteContent;

namespace Sputnik;

internal sealed partial class StickyNoteWindow
{
    private sealed record ColumnBoundary(TableTarget Target, double X, double Left, double Right, double Top, double Bottom)
    {
        internal double Clamp(double x)
        {
            double minimum = Math.Min(48, (Right - Left) * .30);
            return Compatibility.Clamp(x, Left + minimum, Right - minimum);
        }
    }

    private sealed class ColumnGuide(RichTextBox editor, ColumnBoundary boundary) : Adorner(editor)
    {
        internal readonly ColumnBoundary Boundary = boundary;
        internal double Position { get; private set; } = boundary.X;
        internal void Move(double x) { Position = Boundary.Clamp(x); InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            var pen = new Pen((Brush)editor.FindResource("ThemeFocus"), 2);
            dc.DrawLine(pen, new Point(Position, Boundary.Top), new Point(Position, Boundary.Bottom));
        }
    }

    private ColumnGuide? columnDrag;

    // WPF's built-in hit area is only one DIP and its resize stores absolute
    // pixel widths. Hit-test both sides of the divider and keep star widths.
    private ColumnBoundary? ColumnAt(Point point)
    {
        const double tolerance = 5;
        if (!editor.IsLoaded || !editor.IsMeasureValid || point.X <= tolerance || point.X >= editor.ActualWidth - tolerance) return null;
        TableCell? At(double x) => CellAt(editor.GetPositionFromPoint(new Point(x, point.Y), true));
        var left = At(point.X - tolerance);
        var right = At(point.X + tolerance);
        if (left is null || right is null || left == right || left.Parent != right.Parent ||
            TargetAt(left) is not { } target || target.Table.Columns.Count != target.Columns) return null;
        int column = target.Area.Column;
        if (((TableRow)left.Parent).Cells.IndexOf(right) != column + 1) return null;

        static Rect Start(TableCell c) => c.ContentStart.GetInsertionPosition(LogicalDirection.Forward)
            .GetCharacterRect(LogicalDirection.Forward);
        static Rect End(TableCell c) => c.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)
            .GetCharacterRect(LogicalDirection.Backward);
        var rows = target.Rows;
        double top = Math.Max(0, rows[0].Cells.Min(c => Start(c).Top - c.Padding.Top));
        double bottom = Math.Min(editor.ActualHeight, rows[rows.Count - 1].Cells.Max(c => End(c).Bottom + c.Padding.Bottom + 1));
        if (point.Y < top || point.Y > bottom) return null;

        // Find the actual transition instead of relying on the text origin,
        // which can be indented by a list or shifted by a floating picture.
        double low = point.X - tolerance, high = point.X + tolerance;
        for (int i = 0; i < 6; i++)
        {
            double middle = (low + high) / 2;
            if (At(middle) == left) low = middle;
            else high = middle;
        }
        double x = (low + high) / 2;
        var widths = target.Table.Columns.Select(c => c.Width.Value).ToArray();
        if (!NoteTable.ValidWidths(widths, target.Columns)) return null;
        double available = editor.ViewportWidth - 2 * PlaceholderInset - target.Table.BorderThickness.Left;
        double scale = available / widths.Sum();
        double first = x - widths[column] * scale, last = x + widths[column + 1] * scale;
        if (last - first < 16) return null;
        return new(target, x, first, last, top, bottom);
    }

    private void AttachColumnDrag()
    {
        editor.AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, e) =>
        {
            if (columnDrag is null && (e.LeftButton != MouseButtonState.Released || ColumnAt(e.GetPosition(editor)) is null)) return;
            e.Cursor = Cursors.SizeWE;
            e.Handled = true;
        }), true);
        editor.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is Image or CheckBox ||
                ColumnAt(e.GetPosition(editor)) is not { } boundary || AdornerLayer.GetAdornerLayer(editor) is not { } layer) return;
            e.Handled = true;
            editor.Focus();
            if (e.ClickCount == 2)
            {
                var target = boundary.Target;
                ReplaceTable(target, target.Read().AutoFit(), target.Area.Row, target.Area.Column);
                return;
            }
            if (!editor.CaptureMouse()) return;
            columnDrag = new ColumnGuide(editor, boundary) { IsHitTestVisible = false };
            layer.Add(columnDrag);
        };
        editor.PreviewMouseMove += (_, e) =>
        {
            if (columnDrag is null) return;
            columnDrag.Move(e.GetPosition(editor).X);
            e.Handled = true;
        };
        editor.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || columnDrag is null) return;
            e.Handled = true;
            EndColumnDrag(true);
        };
        editor.LostMouseCapture += (_, _) => EndColumnDrag(false);
    }

    private void EndColumnDrag(bool commit)
    {
        var guide = columnDrag;
        if (guide is null) return;
        columnDrag = null;
        AdornerLayer.GetAdornerLayer(editor)?.Remove(guide);
        if (editor.IsMouseCaptured) editor.ReleaseMouseCapture();
        if (commit) MoveColumn(guide.Boundary, guide.Position);
    }

    private void MoveColumn(ColumnBoundary boundary, double x)
    {
        var target = boundary.Target;
        if (target.Table.Parent is null || Math.Abs(x - boundary.X) < 1) return;
        double fraction = (boundary.Clamp(x) - boundary.Left) / (boundary.Right - boundary.Left);
        var result = target.Read().MoveBoundary(target.Area.Column, fraction);
        ReplaceTable(target, result, target.Area.Row, target.Area.Column);
    }
}
