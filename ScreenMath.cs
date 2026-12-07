namespace MouseBridge;

public static class ScreenMath
{
    public static (int X, int Y) NormalizeAbsolute(
        double x,
        double y,
        int left,
        int top,
        int width,
        int height)
    {
        var maxX = Math.Max(1, width - 1);
        var maxY = Math.Max(1, height - 1);
        var nx = (int)Math.Round((x - left) * 65535.0 / maxX);
        var ny = (int)Math.Round((y - top) * 65535.0 / maxY);
        return (Math.Clamp(nx, 0, 65535), Math.Clamp(ny, 0, 65535));
    }

    public static (double X, double Y) DenormalizeAbsolute(
        int nx,
        int ny,
        int left,
        int top,
        int width,
        int height)
    {
        var maxX = Math.Max(1, width - 1);
        var maxY = Math.Max(1, height - 1);
        var x = left + nx * maxX / 65535.0;
        var y = top + ny * maxY / 65535.0;
        return (x, y);
    }

    public static double Clamp01(double value) => Math.Clamp(value, 0.0, 1.0);

    public static bool ReachedReturnEdge(Edge entryEdge, double x, int width, int dx)
    {
        if (width <= 1)
        {
            return true;
        }

        return entryEdge == Edge.Right
            ? dx > 0 && x >= width - 1
            : dx < 0 && x <= 0;
    }
}
