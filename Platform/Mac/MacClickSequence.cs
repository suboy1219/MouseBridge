using System.Diagnostics;

namespace MouseBridge.Platform.Mac;

internal sealed class MacClickSequence
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);
    private const double MaxDistanceSquared = 16;

    private readonly TimeSpan _interval;
    private long _lastDownTimestamp;
    private double _lastX;
    private double _lastY;
    private int _count;

    public MacClickSequence(TimeSpan? interval = null)
    {
        _interval = interval ?? DefaultInterval;
    }

    public int CurrentCount => _count > 0 ? _count : 1;

    public int RegisterDown(double x, double y, long timestamp)
    {
        var dx = x - _lastX;
        var dy = y - _lastY;
        var withinDistance = dx * dx + dy * dy <= MaxDistanceSquared;
        var withinInterval = _count > 0 &&
            Stopwatch.GetElapsedTime(_lastDownTimestamp, timestamp) <= _interval;

        _count = withinDistance && withinInterval ? _count + 1 : 1;
        _lastDownTimestamp = timestamp;
        _lastX = x;
        _lastY = y;
        return _count;
    }

    public void Reset()
    {
        _count = 0;
        _lastDownTimestamp = 0;
        _lastX = 0;
        _lastY = 0;
    }
}
