using System.Windows;

namespace Sputnik;

internal sealed partial class DesktopControls
{
    // Geometry is in monitor-local WPF units, including monitors with a negative origin.
    // The returned rectangles are also the actual button bounds, in favorites order.
    internal static Rect[] Arrange(Rect sprite, Rect area, int count, double orbSize = DefaultOrbSize,
        double spread = 1, double offsetFromPet = DefaultSphereOffset, double? visibleRadius = null, bool straightRows = false)
    {
        if (count <= 0 || area.Width <= 0 || area.Height <= 0) return [];
        double size = Math.Min(orbSize, Math.Min(area.Width, area.Height));
        double gap = MinimumSphereGap + Compatibility.Clamp(spread, 0, 1) * Math.Min(14, size * .2);
        area.Inflate(-Math.Min(MinimumSphereGap, (area.Width - size) / 2),
                     -Math.Min(MinimumSphereGap, (area.Height - size) / 2));
        // Preserve usable click targets even at the smallest scale (31.2 DIPs).
        double[] diameters = [size, Math.Min(size, Math.Max(28, size * .82)), Math.Min(size, Math.Max(25, size * .68))];
        if (straightRows)
        {
            var rows = ArrangeRows(sprite, area, count, diameters, gap, offsetFromPet);
            if (rows.Length > 0) return rows;
        }

        Point center = new(sprite.Left + sprite.Width / 2, sprite.Top + sprite.Height / 2);
        double silhouette = visibleRadius ?? new Vector(sprite.Width, sprite.Height).Length / 2;
        double radius = Math.Max(0, silhouette + size / 2 + offsetFromPet);
        var arcs = new List<SphereArc>(diameters.Length);
        int capacity = 0;
        foreach (double diameter in diameters)
        {
            if (arcs.Count > 0) radius += (arcs[arcs.Count - 1].Diameter + diameter) / 2 + gap;
            var allowed = new Rect(area.Left + diameter / 2, area.Top + diameter / 2,
                Math.Max(0, area.Width - diameter), Math.Max(0, area.Height - diameter));
            var nearest = new Point(Compatibility.Clamp(center.X, allowed.Left, allowed.Right),
                                    Compatibility.Clamp(center.Y, allowed.Top, allowed.Bottom));
            // A pet may be dragged partly outside the monitor.
            if (!allowed.Contains(center)) radius = Math.Max(radius, (nearest - center).Length + .01);
            if (radius < .000001)
            {
                arcs.Add(new SphereArc(diameter, 0, -Math.PI / 2, 2 * Math.PI, 0, 1));
                capacity++;
            }
            else
            {
                var arc = ScreenArcs(center, radius, allowed)
                    .OrderByDescending(a => a.End - a.Start).FirstOrDefault();
                double sweep = arc.End - arc.Start;
                if (sweep < .000001) break;
                double pitch = diameter + gap;
                double step = 2 * Math.Asin(Math.Min(1, pitch / (2 * radius)));
                int fits = pitch > 2 * radius ? 1 : 1 + (int)Math.Floor(Math.Min(Math.PI, sweep) / step);
                arcs.Add(new SphereArc(diameter, radius, (arc.Start + arc.End) / 2, sweep, step, fits));
                capacity += fits;
            }
            if (capacity >= count) break;
        }
        if (capacity > 0) return PlaceArcs(center, arcs, Math.Min(count, capacity), capacity);

        // A very small work area or a huge character may leave no circular arc.
        // Prefer a free side of the silhouette, then page one at a time as a last resort.
        if (!straightRows)
        {
            var rows = ArrangeRows(sprite, area, count, diameters, gap, offsetFromPet);
            if (rows.Length > 0) return rows;
        }
        Point corner = new(center.X < area.Left + area.Width / 2 ? area.Right - size : area.Left,
                           center.Y < area.Top + area.Height / 2 ? area.Bottom - size : area.Top);
        return [new Rect(corner, new Size(size, size))];
    }

    private readonly record struct SphereArc(double Diameter, double Radius, double Middle,
        double Sweep, double Step, int Capacity);

    private static Rect[] PlaceArcs(Point center, List<SphereArc> arcs, int count, int capacity)
    {
        var result = new Rect[count];
        int index = 0, previousCount = 0;
        bool shifted = false;
        // The outermost arc is usually the most constrained. Aim inner rows the
        // same way so they wrap around the pet together, including at a corner.
        var outer = arcs[arcs.Count - 1];
        double direction = outer.Sweep >= 2 * Math.PI - .000001 ? -Math.PI / 2 : outer.Middle;
        foreach (var arc in arcs)
        {
            // Share a partially filled page in proportion to the usable arc lengths.
            int remaining = count - index;
            int n = Math.Min(arc.Capacity, Math.Max(1, (int)Math.Round((double)remaining * arc.Capacity / capacity)));
            capacity -= arc.Capacity;
            n = Math.Max(n, remaining - capacity);
            double span = (n - 1) * arc.Step;
            // Odd/even neighbors are already staggered at the middle. Equal parity
            // needs a half step. Keep the whole row on the visible part of its circle.
            if (previousCount > 0 && (previousCount + n) % 2 == 0) shifted = !shifted;
            double mid = direction + (shifted ? arc.Step / 2 : 0);
            if (arc.Sweep < 2 * Math.PI - .000001)
            {
                double freedom = Math.Max(0, (arc.Sweep - span) / 2);
                double delta = Math.IEEERemainder(mid - arc.Middle, 2 * Math.PI);
                mid = arc.Middle + Compatibility.Clamp(delta, -freedom, freedom);
            }
            for (int i = 0; i < n; i++)
            {
                double angle = mid - span / 2 + i * arc.Step;
                double x = center.X + arc.Radius * Math.Cos(angle);
                double y = center.Y + arc.Radius * Math.Sin(angle);
                result[index++] = new Rect(x - arc.Diameter / 2, y - arc.Diameter / 2, arc.Diameter, arc.Diameter);
            }
            previousCount = n;
        }
        return result;
    }

    private static Rect[] ArrangeRows(Rect sprite, Rect area, int count, double[] diameters, double gap, double offset)
    {
        // Evaluate both horizontal sides first. On a short display a rotated
        // stack beside the pet can fit more full rows than one above or below.
        double pitch = diameters[0] + gap;
        Rect[] best = [];
        int bestRows = 0;
        int targetRows = Math.Min(diameters.Length, (int)Math.Round(Math.Sqrt(count)));
        for (int side = 0; side < 4; side++)
        {
            bool vertical = side >= 2;
            int sign = side % 2 == 0 ? -1 : 1;
            double start = vertical ? area.Top : area.Left;
            double end = vertical ? area.Bottom : area.Right;
            double aim = vertical ? sprite.Top + sprite.Height / 2 : sprite.Left + sprite.Width / 2;
            double near = vertical ? area.Left : area.Top;
            double far = vertical ? area.Right : area.Bottom;
            double edge = vertical ? (sign < 0 ? sprite.Left : sprite.Right) : (sign < 0 ? sprite.Top : sprite.Bottom);
            double origin = Compatibility.Clamp(edge + sign * offset, near, far);
            double room = sign < 0 ? origin - near : far - origin;
            double[] depth = new double[diameters.Length];
            int[] capacities = new int[diameters.Length];
            int rows = 0, capacity = 0;
            for (int row = 0; row < diameters.Length; row++)
            {
                double d = diameters[row];
                double distance = row == 0 ? 0 : (diameters[row - 1] + d) / 2 + gap;
                // Staggering by half the pitch lets the rows nest without touching.
                depth[row] = row == 0 ? d / 2 : depth[row - 1] + Math.Sqrt(distance * distance - pitch * pitch / 4);
                if (depth[row] + d / 2 > room + .000001) break;
                // The first and third rows share the same columns. Reserving
                // the larger radius on the edges keeps the whole grid in bounds.
                double inset = row % 2 == 0 ? diameters[0] : (diameters[0] + d + pitch) / 2;
                capacities[row] = 1 + (int)Math.Floor((end - start - inset + .000001) / pitch);
                if (capacities[row] <= 0) break;
                rows++;
                capacity += capacities[row];
                if (rows >= targetRows && capacity >= count) break;
            }
            int take = Math.Min(count, capacity);
            if (take == 0 || take < best.Length || (take == best.Length && rows <= bestRows)) continue;
            bestRows = rows;
            var cells = new int[rows];
            // Keep the first and third rows aligned and give the middle row the
            // extra position when there is one (e.g. 3 / 4 / 3 for ten favorites).
            for (int i = 0; i < take;)
                for (int j = 0; j < rows && i < take; j++)
                {
                    int row = rows > 1 && j < 2 ? 1 - j : j;
                    if (cells[row] < capacities[row]) { cells[row]++; i++; }
                }

            var positions = new Rect[take];
            double left = double.PositiveInfinity, right = double.NegativeInfinity;
            int index = 0;
            for (int row = 0; row < rows; row++)
            {
                double d = diameters[row];
                double first = (Math.Floor((cells[0] - cells[row]) / 2d) + row % 2 * .5) * pitch;
                double v = origin + sign * depth[row] - d / 2;
                for (int i = 0; i < cells[row]; i++)
                {
                    double u = first + i * pitch - d / 2;
                    left = Math.Min(left, u);
                    right = Math.Max(right, u + d);
                    positions[index++] = vertical ? new Rect(v, u, d, d) : new Rect(u, v, d, d);
                }
            }
            double shift = Compatibility.Clamp(aim - (left + right) / 2, start - left, Math.Max(start - left, end - right));
            for (int i = 0; i < take; i++) positions[i].Offset(vertical ? 0 : shift, vertical ? shift : 0);
            best = positions;
            if (take == count && rows >= targetRows) break;
        }
        return best;
    }

    private static List<(double Start, double End)> ScreenArcs(Point center, double radius, Rect allowed)
    {
        double turn = 2 * Math.PI;
        var cuts = new List<double> { 0, turn };
        foreach (double edge in new[] { allowed.Left, allowed.Right })
        {
            double value = (edge - center.X) / radius;
            if (value < -1 || value > 1) continue;
            double angle = Math.Acos(value);
            cuts.Add(angle);
            cuts.Add(turn - angle);
        }
        foreach (double edge in new[] { allowed.Top, allowed.Bottom })
        {
            double value = (edge - center.Y) / radius;
            if (value < -1 || value > 1) continue;
            double angle = Math.Asin(value);
            cuts.Add((angle + turn) % turn);
            cuts.Add((Math.PI - angle + turn) % turn);
        }
        cuts.Sort();
        var arcs = new List<(double Start, double End)>();
        for (int index = 1; index < cuts.Count; index++)
        {
            double start = cuts[index - 1], end = cuts[index];
            if (end - start < .000001) continue;
            double middle = (start + end) / 2;
            if (!allowed.Contains(new Point(center.X + radius * Math.Cos(middle), center.Y + radius * Math.Sin(middle)))) continue;
            if (arcs.Count > 0 && Math.Abs(arcs[arcs.Count - 1].End - start) < .000001)
                arcs[arcs.Count - 1] = (arcs[arcs.Count - 1].Start, end);
            else arcs.Add((start, end));
        }
        if (arcs.Count > 1 && arcs[0].Start < .000001 && Math.Abs(arcs[arcs.Count - 1].End - turn) < .000001)
        {
            arcs[arcs.Count - 1] = (arcs[arcs.Count - 1].Start, arcs[0].End + turn);
            arcs.RemoveAt(0);
        }
        return arcs;
    }
}
