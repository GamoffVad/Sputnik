using System.Windows;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class SphereLayoutTests
{
    private static Point Center(Rect rect) => rect.TopLeft + new Vector(rect.Width / 2, rect.Height / 2);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargeShortcutsStayNearThePetAtEveryCorner(bool straight)
    {
        var area = new Rect(-1920, -40, 1920, 1040);
        foreach (int x in new[] { 105, 196, 1724, 1815 })
        foreach (int y in new[] { 110, 196, 844, 930 })
        {
            var pet = new Rect(area.X + x - 81, area.Y + y - 99, 162, 198);
            var positions = DesktopControls.Arrange(pet, area, 10, 83.2, .9, 10, straightRows: straight);
            Assert.Equal(10, positions.Length);
            Assert.InRange(positions.Select(p => p.Width).Distinct().Count(), 2, 3);
            Assert.Equal(83.2, positions[0].Width, 5);
            Assert.True(positions[9].Width < positions[0].Width);
            foreach (Rect p in positions)
            {
                Assert.True(area.Contains(p));
                Point point = Center(p);
                var nearest = new Point(Math.Clamp(point.X, pet.Left, pet.Right), Math.Clamp(point.Y, pet.Top, pet.Bottom));
                Assert.True((point - nearest).Length >= p.Width / 2 + 9.999, $"Lost clearance at {p} for {pet}");
                Assert.True((Center(p) - Center(pet)).Length < 425, $"Distant shortcut at {p} for {pet}");
            }
        }
    }

    [Fact]
    public void CurvedRowsStaggerAboutTheInwardDiagonal()
    {
        var area = new Rect(0, 0, 1920, 1040);
        var pet = new Rect(1643, 745, 162, 198);
        var positions = DesktopControls.Arrange(pet, area, 10, 83.2, .9, 10);
        var rings = positions.GroupBy(p => p.Width).ToArray();
        Assert.Equal(new[]{4, 6}, rings.Select(r => r.Count()));
        var center = Center(pet);
        double Angle(Rect p)
        {
            double angle = Math.Atan2(Center(p).Y - center.Y, Center(p).X - center.X);
            return angle > 0 ? angle - 2 * Math.PI : angle;
        }
        var axes = rings.Select(r => r.Average(Angle)).ToArray();
        Assert.InRange(Math.Abs(axes[0] + Math.PI * .75), 0, .001);
        double outerStep = Angle(rings[1].ElementAt(1)) - Angle(rings[1].First());
        Assert.Equal(outerStep / 2, Math.Abs(axes[0] - axes[1]), 5);
        foreach (var ring in rings)
        {
            double radius = (Center(ring.First()) - center).Length;
            Assert.All(ring, item => Assert.Equal(radius, (Center(item) - center).Length, 5));
        }
    }

    [Fact]
    public void StraightRowsNestAtHalfPitchAndBecomeSmaller()
    {
        var area = new Rect(0, 0, 1280, 720);
        var pet = new Rect(1060, 480, 170, 190);
        var positions = DesktopControls.Arrange(pet, area, 10, 83.2, .9, 10, straightRows: true);
        var rows = positions.GroupBy(r => r.Top).ToArray();
        Assert.Equal(new[]{3, 4, 3}, rows.Select(r => r.Count()));
        Assert.Equal(pet.Top - 10, rows[0].First().Bottom, 5);
        double pitch = Center(positions[1]).X - Center(positions[0]).X;
        for (int i = 1; i < rows.Length; i++)
        {
            var current = rows[i].First();
            var previous = rows[i - 1].First();
            Assert.True(current.Width < previous.Width && current.Top < previous.Top);
            Assert.Equal(pitch / 2, Math.Abs(Center(current).X - Center(previous).X), 5);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PageSizeFollowsAvailableSpaceAndDoesNotStopAtNineOrEighteen(bool straight)
    {
        var area = new Rect(0, 0, 1920, 1080);
        var pet = new Rect(774, 365, 320, 320);
        Rect[] Layout(double size, int count) =>
            DesktopControls.Arrange(pet, area, count, size, .6, 10, straightRows: straight);
        var many = Layout(52, 200);
        Assert.True(many.Length > 18);
        Assert.Equal(3, many.Select(r => r.Width).Distinct().Count());
        Assert.True(many.Length > Layout(83.2, 200).Length);
        Assert.True(many.Length < Layout(31.2, 200).Length);
        Assert.Equal(many, Layout(52, many.Length));
        Assert.Empty(Layout(52, 0));
        Assert.Single(Layout(52, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoOverlapOrClippingOnSmallAndOffsetMonitors(bool straight)
    {
        var random = new Random(226);
        for (int test = 0; test < 1800; test++)
        {
            var work = new Rect(random.Next(-2000, 200), random.Next(-900, 200), random.Next(100, 2350), random.Next(100, 1300));
            var pet = new Rect(work.Left + random.Next(-170, (int)work.Width), work.Top + random.Next(-170, (int)work.Height),
                random.Next(46, 370), random.Next(46, 370));
            double size = new[] { 31.2, 52, 83.2 }[test % 3];
            double offset = new[] { -400d, -50, 0, 10, 80 }[test % 5];
            double spread = random.NextDouble();
            int requested = random.Next(1, 140);
            var positions = DesktopControls.Arrange(pet, work, requested, size, spread, offset, straightRows: straight);
            string sample = $"Test {test}, work {work}, pet {pet}, size {size}, offset {offset}, spread {spread}, count {requested}";
            Assert.InRange(positions.Length, 1, requested);
            Assert.InRange(positions.Select(r => r.Width).Distinct().Count(), 1, 3);
            for (int i = 0; i < positions.Length; i++)
            {
                var item = positions[i];
                Assert.True(work.Contains(item), $"Clipped {item}. {sample}");
                Assert.InRange(item.Width, 25, size);
                Assert.Equal(item.Width, item.Height);
                if (i > 0) Assert.True(item.Width <= positions[i - 1].Width);
                for (int j = 0; j < i; j++)
                {
                    var prior = positions[j];
                    double gap = (Center(item) - Center(prior)).Length - (item.Width + prior.Width) / 2;
                    if (gap < 4.999) Assert.Fail($"Gap {gap} for {item}, {prior}. {sample}");
                }
            }
            int tail = random.Next(1, positions.Length + 1);
            Assert.Equal(tail, DesktopControls.Arrange(pet, work, tail, size, spread, offset, straightRows: straight).Length);
        }
    }
}
