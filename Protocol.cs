using System.Buffers.Binary;
using System.Text;

namespace MouseBridge;

public enum Edge : byte
{
    Left = 0,
    Right = 1
}

public enum Role : byte
{
    Host = 1,
    Client = 2
}

public enum MouseButton : byte
{
    Left = 0,
    Right = 1,
    Middle = 2,
    X1 = 3,
    X2 = 4
}

public enum KeySource : byte
{
    WindowsVk = 0,
    MacKeycode = 1
}

public abstract record WireMessage;

public sealed record HelloMessage(
    Role Role,
    string Name,
    int ScreenWidth,
    int ScreenHeight,
    bool PairingRequired,
    string Nonce) : WireMessage;

public sealed record EnterRemoteMessage(Edge Edge, float YRatio) : WireMessage;

public sealed record LeaveRemoteMessage : WireMessage;

public sealed record MouseMoveMessage(int Dx, int Dy) : WireMessage;

public sealed record MouseButtonMessage(MouseButton Button, bool Down) : WireMessage;

public sealed record MouseWheelMessage(int Delta, bool Horizontal) : WireMessage;

public sealed record KeyMessage(
    ushort Code,
    ushort Scan,
    bool Down,
    bool Extended,
    KeySource Source) : WireMessage;

public sealed record PairProofMessage(string Proof) : WireMessage;

public sealed record PairResultMessage(bool Ok, string Reason) : WireMessage;

public sealed record HeartbeatMessage : WireMessage;

public static class Wire
{
    public const ushort ProtocolVersion = 2;
    private const int MaxPayload = 1024 * 1024;

    public static void Write(Stream stream, WireMessage message)
    {
        using var payload = new MemoryStream(128);
        using (var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            switch (message)
            {
                case HelloMessage hello:
                    writer.Write((byte)MessageType.Hello);
                    writer.Write(ProtocolVersion);
                    writer.Write((byte)hello.Role);
                    WriteString(writer, hello.Name);
                    writer.Write(hello.ScreenWidth);
                    writer.Write(hello.ScreenHeight);
                    writer.Write(hello.PairingRequired);
                    WriteString(writer, hello.Nonce);
                    break;
                case EnterRemoteMessage enter:
                    writer.Write((byte)MessageType.EnterRemote);
                    writer.Write((byte)enter.Edge);
                    writer.Write(enter.YRatio);
                    break;
                case LeaveRemoteMessage:
                    writer.Write((byte)MessageType.LeaveRemote);
                    break;
                case MouseMoveMessage move:
                    writer.Write((byte)MessageType.MouseMove);
                    writer.Write(move.Dx);
                    writer.Write(move.Dy);
                    break;
                case MouseButtonMessage button:
                    writer.Write((byte)MessageType.MouseButton);
                    writer.Write((byte)button.Button);
                    writer.Write(button.Down);
                    break;
                case MouseWheelMessage wheel:
                    writer.Write((byte)MessageType.MouseWheel);
                    writer.Write(wheel.Delta);
                    writer.Write(wheel.Horizontal);
                    break;
                case KeyMessage key:
                    writer.Write((byte)MessageType.Key);
                    writer.Write(key.Code);
                    writer.Write(key.Scan);
                    writer.Write(key.Down);
                    writer.Write(key.Extended);
                    writer.Write((byte)key.Source);
                    break;
                case PairProofMessage proof:
                    writer.Write((byte)MessageType.PairProof);
                    WriteString(writer, proof.Proof);
                    break;
                case PairResultMessage result:
                    writer.Write((byte)MessageType.PairResult);
                    writer.Write(result.Ok);
                    WriteString(writer, result.Reason);
                    break;
                case HeartbeatMessage:
                    writer.Write((byte)MessageType.Heartbeat);
                    break;
                default:
                    throw new InvalidOperationException($"不支持的消息类型: {message.GetType().Name}");
            }
        }

        var payloadBytes = payload.ToArray();
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payloadBytes.Length);
        stream.Write(header);
        stream.Write(payloadBytes);
        stream.Flush();
    }

    public static WireMessage Read(Stream stream)
    {
        Span<byte> header = stackalloc byte[4];
        ReadExactly(stream, header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxPayload)
        {
            throw new InvalidDataException($"非法帧长度: {length}");
        }

        var payload = new byte[length];
        ReadExactly(stream, payload);
        using var reader = new BinaryReader(new MemoryStream(payload), Encoding.UTF8, leaveOpen: false);
        var type = (MessageType)reader.ReadByte();
        WireMessage message = type switch
        {
            MessageType.Hello => ReadHello(reader),
            MessageType.EnterRemote => new EnterRemoteMessage(
                (Edge)reader.ReadByte(),
                reader.ReadSingle()),
            MessageType.LeaveRemote => new LeaveRemoteMessage(),
            MessageType.MouseMove => new MouseMoveMessage(reader.ReadInt32(), reader.ReadInt32()),
            MessageType.MouseButton => new MouseButtonMessage(
                (MouseButton)reader.ReadByte(),
                reader.ReadBoolean()),
            MessageType.MouseWheel => new MouseWheelMessage(
                reader.ReadInt32(),
                reader.ReadBoolean()),
            MessageType.Key => new KeyMessage(
                reader.ReadUInt16(),
                reader.ReadUInt16(),
                reader.ReadBoolean(),
                reader.ReadBoolean(),
                (KeySource)reader.ReadByte()),
            MessageType.PairProof => new PairProofMessage(ReadString(reader)),
            MessageType.PairResult => new PairResultMessage(
                reader.ReadBoolean(),
                ReadString(reader)),
            MessageType.Heartbeat => new HeartbeatMessage(),
            _ => throw new InvalidDataException($"未知消息类型: {(byte)type}")
        };
        if (reader.BaseStream.Position != length)
        {
            throw new InvalidDataException(
                $"消息长度不匹配: 类型 {(byte)type}, 实际 {length}, 已读 {reader.BaseStream.Position}");
        }
        return message;
    }

    private static HelloMessage ReadHello(BinaryReader reader)
    {
        var version = reader.ReadUInt16();
        if (version != ProtocolVersion)
        {
            throw new InvalidDataException($"协议版本不匹配: 对端 {version}, 本机 {ProtocolVersion}");
        }
        var role = (Role)reader.ReadByte();
        var name = ReadString(reader);
        var width = reader.ReadInt32();
        var height = reader.ReadInt32();
        var pairingRequired = reader.ReadBoolean();
        var nonce = ReadString(reader);
        return new HelloMessage(role, name, width, height, pairingRequired, nonce);
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
        {
            throw new ArgumentException("字符串过长");
        }
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = reader.ReadUInt16();
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }
        return Encoding.UTF8.GetString(bytes);
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read == 0)
            {
                throw new EndOfStreamException();
            }
            offset += read;
        }
    }

    private enum MessageType : byte
    {
        Hello = 1,
        EnterRemote = 2,
        LeaveRemote = 3,
        MouseMove = 0x10,
        MouseButton = 0x11,
        MouseWheel = 0x12,
        Key = 0x13,
        PairProof = 0x30,
        PairResult = 0x31,
        Heartbeat = 0x20
    }
}
