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

    public static Edge Opposite(Edge edge) => edge switch
    {
        Edge.Left => Edge.Right,
        Edge.Right => Edge.Left,
        Edge.Top => Edge.Bottom,
        Edge.Bottom => Edge.Top,
        _ => Edge.Right
    };

    public static (double X, double Y) EdgePoint(
        Edge edge,
        double ratio,
        int width,
        int height)
    {
        var position = Clamp01(ratio);
        var maxX = Math.Max(0, width - 1);
        var maxY = Math.Max(0, height - 1);
        return edge switch
        {
            Edge.Left => (0, position * maxY),
            Edge.Right => (maxX, position * maxY),
            Edge.Top => (position * maxX, 0),
            Edge.Bottom => (position * maxX, maxY),
            _ => (position * maxX, position * maxY)
        };
    }

    public static float EdgeRatio(
        Edge edge,
        int x,
        int y,
        int left,
        int top,
        int width,
        int height)
    {
        var maxX = Math.Max(1, width - 1);
        var maxY = Math.Max(1, height - 1);
        var ratio = edge is Edge.Top or Edge.Bottom
            ? (x - left) / (double)maxX
            : (y - top) / (double)maxY;
        return (float)Clamp01(ratio);
    }

    public static bool ReachedReturnEdge(Edge entryEdge, double x, int width, int dx)
        => ReachedReturnEdge(entryEdge, x, 0, width, 1, dx, 0);

    public static bool ReachedReturnEdge(
        Edge entryEdge,
        double x,
        double y,
        int width,
        int height,
        int dx,
        int dy)
    {
        return entryEdge switch
        {
            Edge.Right => width <= 1 || (dx > 0 && x >= width - 1),
            Edge.Left => width <= 1 || (dx < 0 && x <= 0),
            Edge.Bottom => height <= 1 || (dy > 0 && y >= height - 1),
            Edge.Top => height <= 1 || (dy < 0 && y <= 0),
            _ => false
        };
    }
}
