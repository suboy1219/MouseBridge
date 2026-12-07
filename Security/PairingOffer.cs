namespace MouseBridge.Security;

public sealed class PairingOffer
{
    private readonly DateTimeOffset _expiresAt;

    private PairingOffer(string code, DateTimeOffset expiresAt)
    {
        Code = code;
        _expiresAt = expiresAt;
    }

    public string Code { get; private set; }

    public bool IsActive =>
        Code.Length > 0 && DateTimeOffset.UtcNow < _expiresAt;

    public static PairingOffer Create(TimeSpan? lifetime = null)
    {
        var duration = lifetime ?? TimeSpan.FromMinutes(10);
        return new PairingOffer(
            Pairing.GenerateCode(),
            DateTimeOffset.UtcNow.Add(duration));
    }

    public void Consume() => Code = "";

    public void Print(string bind, int port)
    {
        Console.WriteLine();
        Console.WriteLine("================ 配对模式 ================");
        Console.WriteLine($"配对码: {Pairing.FormatCode(Code)}");
        Console.WriteLine($"有效期: {_expiresAt.ToLocalTime():HH:mm:ss} 前（10 分钟）");
        Console.WriteLine("在接着键鼠的主机上运行:");
        Console.WriteLine($"  MouseBridge host --peer <本机IP>:{port} --pair");
        Console.WriteLine($"本机监听: {bind}");
        Console.WriteLine("==========================================");
        Console.WriteLine();
    }
}
