namespace MouseBridge;

public readonly record struct HeldKey(ushort Code, ushort Scan, bool Extended);

public sealed class KeyboardKeyTracker
{
    private readonly Dictionary<ushort, HeldKey> _local = [];
    private readonly Dictionary<ushort, HeldKey> _remote = [];

    public int LocalCount => _local.Count;
    public int RemoteCount => _remote.Count;

    public void TrackLocal(ushort code, ushort scan, bool down, bool extended)
    {
        if (down)
        {
            _local[code] = new HeldKey(code, scan, extended);
        }
        else
        {
            _local.Remove(code);
        }
    }

    public void TrackRemote(ushort code, ushort scan, bool down, bool extended)
    {
        if (down)
        {
            _remote[code] = new HeldKey(code, scan, extended);
        }
        else
        {
            _remote.Remove(code);
        }
    }

    public HeldKey[] ClearLocal()
    {
        var held = _local.Values.ToArray();
        _local.Clear();
        return held;
    }

    public HeldKey[] ClearRemote()
    {
        var held = _remote.Values.ToArray();
        _remote.Clear();
        return held;
    }
}
