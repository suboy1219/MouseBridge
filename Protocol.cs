using System.Buffers.Binary;
using System.Text;

namespace MouseBridge;

public enum Edge : byte
{
    Left = 0,
    Right = 1,
    Top = 2,
    Bottom = 3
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

public sealed record EnterRemoteMessage(Edge Edge, float Ratio) : WireMessage;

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

public sealed record KeyboardStateMessage(bool CapsLock) : WireMessage;

public sealed record ClipboardTextMessage(string Text) : WireMessage;

public enum TransferEntryKind : byte
{
    File = 0,
    Directory = 1
}

public sealed record TransferEntry(
    string RelativePath,
    TransferEntryKind Kind,
    long Length,
    long LastWriteUtcTicks);

public sealed record FileOfferMessage(
    string TransferId,
    long TotalBytes,
    TransferEntry[] Entries) : WireMessage;

public sealed record FileAcceptMessage(
    string TransferId,
    int InitialCredit) : WireMessage;

public sealed record FileChunkMessage(
    string TransferId,
    int FileIndex,
    long Offset,
    byte[] Data) : WireMessage;

public sealed record FileCreditMessage(
    string TransferId,
    int Bytes) : WireMessage;

public sealed record FileFinishMessage(string TransferId) : WireMessage;

public sealed record FileResultMessage(
    string TransferId,
    bool Ok,
    string Message) : WireMessage;

public sealed record FileCancelMessage(
    string TransferId,
    string Reason) : WireMessage;

public sealed record PairProofMessage(string Proof) : WireMessage;

public sealed record PairResultMessage(bool Ok, string Reason) : WireMessage;

public sealed record HeartbeatMessage : WireMessage;

public static class Wire
{
    public const ushort ProtocolVersion = 6;
    public const int MaxTransferEntries = 50_000;
    public const int MaxTransferPathLength = 4096;
    public const int MaxFileChunkBytes = 256 * 1024;
    public const int MaxClipboardTextBytes = 2 * 1024 * 1024;
    private const int MaxPayload = 8 * 1024 * 1024;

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
                    writer.Write(enter.Ratio);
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
                case KeyboardStateMessage keyboardState:
                    writer.Write((byte)MessageType.KeyboardState);
                    writer.Write(keyboardState.CapsLock);
                    break;
                case ClipboardTextMessage clipboardText:
                    writer.Write((byte)MessageType.ClipboardText);
                    WriteClipboardText(writer, clipboardText.Text);
                    break;
                case FileOfferMessage offer:
                    writer.Write((byte)MessageType.FileOffer);
                    WriteString(writer, offer.TransferId);
                    writer.Write(offer.TotalBytes);
                    writer.Write(offer.Entries.Length);
                    foreach (var entry in offer.Entries)
                    {
                        WriteString(writer, entry.RelativePath);
                        writer.Write((byte)entry.Kind);
                        writer.Write(entry.Length);
                        writer.Write(entry.LastWriteUtcTicks);
                    }
                    break;
                case FileAcceptMessage accept:
                    writer.Write((byte)MessageType.FileAccept);
                    WriteString(writer, accept.TransferId);
                    writer.Write(accept.InitialCredit);
                    break;
                case FileChunkMessage chunk:
                    writer.Write((byte)MessageType.FileChunk);
                    WriteString(writer, chunk.TransferId);
                    writer.Write(chunk.FileIndex);
                    writer.Write(chunk.Offset);
                    writer.Write(chunk.Data.Length);
                    writer.Write(chunk.Data);
                    break;
                case FileCreditMessage credit:
                    writer.Write((byte)MessageType.FileCredit);
                    WriteString(writer, credit.TransferId);
                    writer.Write(credit.Bytes);
                    break;
                case FileFinishMessage finish:
                    writer.Write((byte)MessageType.FileFinish);
                    WriteString(writer, finish.TransferId);
                    break;
                case FileResultMessage result:
                    writer.Write((byte)MessageType.FileResult);
                    WriteString(writer, result.TransferId);
                    writer.Write(result.Ok);
                    WriteString(writer, result.Message);
                    break;
                case FileCancelMessage cancel:
                    writer.Write((byte)MessageType.FileCancel);
                    WriteString(writer, cancel.TransferId);
                    WriteString(writer, cancel.Reason);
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
            MessageType.KeyboardState => new KeyboardStateMessage(
                reader.ReadBoolean()),
            MessageType.ClipboardText => ReadClipboardText(reader),
            MessageType.FileOffer => ReadFileOffer(reader),
            MessageType.FileAccept => new FileAcceptMessage(
                ReadString(reader),
                reader.ReadInt32()),
            MessageType.FileChunk => ReadFileChunk(reader),
            MessageType.FileCredit => new FileCreditMessage(
                ReadString(reader),
                reader.ReadInt32()),
            MessageType.FileFinish => new FileFinishMessage(ReadString(reader)),
            MessageType.FileResult => new FileResultMessage(
                ReadString(reader),
                reader.ReadBoolean(),
                ReadString(reader)),
            MessageType.FileCancel => new FileCancelMessage(
                ReadString(reader),
                ReadString(reader)),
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

    private static FileOfferMessage ReadFileOffer(BinaryReader reader)
    {
        var transferId = ReadString(reader);
        var totalBytes = reader.ReadInt64();
        var count = reader.ReadInt32();
        if (count <= 0 || count > MaxTransferEntries)
        {
            throw new InvalidDataException($"非法文件条目数: {count}");
        }

        var entries = new TransferEntry[count];
        for (var i = 0; i < count; i++)
        {
            var path = ReadString(reader);
            if (path.Length == 0 || path.Length > MaxTransferPathLength)
            {
                throw new InvalidDataException($"非法文件路径长度: {path.Length}");
            }

            var kind = (TransferEntryKind)reader.ReadByte();
            if (kind is not TransferEntryKind.File and not TransferEntryKind.Directory)
            {
                throw new InvalidDataException($"非法文件条目类型: {(byte)kind}");
            }

            var length = reader.ReadInt64();
            var ticks = reader.ReadInt64();
            if (length < 0 || (kind == TransferEntryKind.Directory && length != 0))
            {
                throw new InvalidDataException($"非法文件长度: {length}");
            }

            entries[i] = new TransferEntry(path, kind, length, ticks);
        }

        if (totalBytes < 0)
        {
            throw new InvalidDataException($"非法传输总量: {totalBytes}");
        }

        return new FileOfferMessage(transferId, totalBytes, entries);
    }

    private static FileChunkMessage ReadFileChunk(BinaryReader reader)
    {
        var transferId = ReadString(reader);
        var fileIndex = reader.ReadInt32();
        var offset = reader.ReadInt64();
        var length = reader.ReadInt32();
        if (fileIndex < 0 || offset < 0 || length <= 0 || length > MaxFileChunkBytes)
        {
            throw new InvalidDataException($"非法文件块: index={fileIndex}, offset={offset}, length={length}");
        }

        var data = reader.ReadBytes(length);
        if (data.Length != length)
        {
            throw new EndOfStreamException();
        }
        return new FileChunkMessage(transferId, fileIndex, offset, data);
    }

    private static void WriteClipboardText(BinaryWriter writer, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxClipboardTextBytes)
        {
            throw new ArgumentException(
                $"剪贴板文本超过 {MaxClipboardTextBytes} 字节上限");
        }
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static ClipboardTextMessage ReadClipboardText(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length < 0 || length > MaxClipboardTextBytes)
        {
            throw new InvalidDataException($"非法剪贴板文本长度: {length}");
        }

        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }
        return new ClipboardTextMessage(Encoding.UTF8.GetString(bytes));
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
        KeyboardState = 0x14,
        ClipboardText = 0x50,
        FileOffer = 0x40,
        FileAccept = 0x41,
        FileChunk = 0x42,
        FileCredit = 0x43,
        FileFinish = 0x44,
        FileResult = 0x45,
        FileCancel = 0x46,
        PairProof = 0x30,
        PairResult = 0x31,
        Heartbeat = 0x20
    }
}
