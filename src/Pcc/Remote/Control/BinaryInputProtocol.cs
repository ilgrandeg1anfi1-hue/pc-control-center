using System.Buffers.Binary;
using System.Text;

namespace Pcc.Remote.Control;

public enum InputOpcode : byte
{
    MouseMoveRel = 0x01,
    MouseMoveAbs = 0x02,
    MouseButton = 0x03,
    MouseWheel = 0x04,
    KeyScancode = 0x10,
    KeyUnicode = 0x11,
    KeyModSync = 0x12,
    TouchFrame = 0x20,
    SystemCmd = 0x30,
    HostCursorState = 0x40,
}

public enum TouchContactState : byte
{
    Down = 0,
    Move = 1,
    Up = 2,
    Cancel = 3,
}

public enum SystemCommand : byte
{
    SendSas = 0x01,
    ReleaseAll = 0x02,
    SwitchMonitor = 0x03,
}

public readonly record struct TouchContact(
    byte Id,
    TouchContactState State,
    ushort X,
    ushort Y,
    ushort Width,
    ushort Height,
    byte Pressure);

public readonly record struct DecodedInput(
    InputOpcode Opcode,
    ushort Seq = 0,
    short Dx = 0,
    short Dy = 0,
    ushort X = 0,
    ushort Y = 0,
    byte MonitorId = 0,
    byte Button = 0,
    bool Down = false,
    byte Flags = 0,
    ushort Scancode = 0,
    bool Extended = false,
    string? Text = null,
    byte ModMask = 0,
    TouchContact[]? Contacts = null,
    SystemCommand SysCmd = 0);

/// Zero-dependency Little-Endian binary codec matching desktop_remote_control_research_spec.md §4.2.
public static class BinaryInputProtocol
{
    public const int MaxTouchContacts = 10;
    public const int MaxUnicodeUnits = 120;
    public const int TouchContactSize = 12;
    public const int HostCursorStateSize = 10;

    /// Returns true if incoming u16 sequence number is strictly newer than lastSeen (wrap-around safe).
    public static bool IsSeqNewer(ushort seq, ushort lastSeen, bool hasSeen)
    {
        if (!hasSeen) return true;
        var diff = unchecked((ushort)(seq - lastSeen));
        return diff > 0 && diff < 32768;
    }

    /// Fuzz-safe decoder: returns false on truncated, oversized, or unknown packets without throwing.
    public static bool TryDecode(ReadOnlySpan<byte> buf, out DecodedInput msg)
    {
        msg = default;
        if (buf.IsEmpty) return false;

        var op = (InputOpcode)buf[0];
        switch (op)
        {
            case InputOpcode.MouseMoveRel:
                if (buf.Length < 7) return false;
                msg = new DecodedInput(
                    Opcode: op,
                    Seq: BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(1, 2)),
                    Dx: BinaryPrimitives.ReadInt16LittleEndian(buf.Slice(3, 2)),
                    Dy: BinaryPrimitives.ReadInt16LittleEndian(buf.Slice(5, 2)));
                return true;

            case InputOpcode.MouseMoveAbs:
                if (buf.Length < 8) return false;
                msg = new DecodedInput(
                    Opcode: op,
                    Seq: BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(1, 2)),
                    MonitorId: buf[3],
                    X: BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(4, 2)),
                    Y: BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(6, 2)));
                return true;

            case InputOpcode.MouseButton:
                if (buf.Length < 3) return false;
                var button = buf[1];
                if (button > 4) return false;
                var state = buf[2];
                if (state > 1) return false;
                msg = new DecodedInput(Opcode: op, Button: button, Down: state == 1);
                return true;

            case InputOpcode.MouseWheel:
                if (buf.Length < 8) return false;
                msg = new DecodedInput(
                    Opcode: op,
                    Seq: BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(1, 2)),
                    Dx: BinaryPrimitives.ReadInt16LittleEndian(buf.Slice(3, 2)),
                    Dy: BinaryPrimitives.ReadInt16LittleEndian(buf.Slice(5, 2)),
                    Flags: buf[7]);
                return true;

            case InputOpcode.KeyScancode:
                if (buf.Length < 4) return false;
                var scancode = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(1, 2));
                var flags = buf[3];
                msg = new DecodedInput(
                    Opcode: op,
                    Scancode: scancode,
                    Down: (flags & 0x01) != 0,
                    Extended: (flags & 0x02) != 0,
                    Flags: flags);
                return true;

            case InputOpcode.KeyUnicode:
                if (buf.Length < 2) return false;
                var units = buf[1];
                if (units > MaxUnicodeUnits) return false;
                var expectedBytes = 2 + units * 2;
                if (buf.Length < expectedBytes) return false;
                var text = units == 0
                    ? string.Empty
                    : Encoding.Unicode.GetString(buf.Slice(2, units * 2));
                msg = new DecodedInput(Opcode: op, Text: text);
                return true;

            case InputOpcode.KeyModSync:
                if (buf.Length < 2) return false;
                msg = new DecodedInput(Opcode: op, ModMask: buf[1]);
                return true;

            case InputOpcode.TouchFrame:
                if (buf.Length < 2) return false;
                var count = buf[1];
                if (count > MaxTouchContacts) return false;
                if (buf.Length < 2 + count * TouchContactSize) return false;
                var contacts = new TouchContact[count];
                var offset = 2;
                for (var i = 0; i < count; i++)
                {
                    var c = buf.Slice(offset, TouchContactSize);
                    var st = c[1];
                    if (st > (byte)TouchContactState.Cancel) return false;
                    contacts[i] = new TouchContact(
                        Id: c[0],
                        State: (TouchContactState)st,
                        X: BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(2, 2)),
                        Y: BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(4, 2)),
                        Width: BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(6, 2)),
                        Height: BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(8, 2)),
                        Pressure: c[10]);
                    offset += TouchContactSize;
                }
                msg = new DecodedInput(Opcode: op, Contacts: contacts);
                return true;

            case InputOpcode.SystemCmd:
                if (buf.Length < 2) return false;
                var cmd = buf[1];
                if (cmd is < (byte)SystemCommand.SendSas or > (byte)SystemCommand.SwitchMonitor) return false;
                msg = new DecodedInput(Opcode: op, SysCmd: (SystemCommand)cmd);
                return true;

            default:
                return false;
        }
    }

    public static byte[] EncodeHostCursorState(ushort seq, bool visible, byte shape, ushort x, ushort y, byte monitorId)
    {
        var buf = new byte[HostCursorStateSize];
        WriteHostCursorState(buf, seq, visible, shape, x, y, monitorId);
        return buf;
    }

    public static void WriteHostCursorState(Span<byte> buf, ushort seq, bool visible, byte shape, ushort x, ushort y, byte monitorId)
    {
        buf[0] = (byte)InputOpcode.HostCursorState;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(1, 2), seq);
        buf[3] = visible ? (byte)1 : (byte)0;
        buf[4] = shape;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(5, 2), x);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.Slice(7, 2), y);
        buf[9] = monitorId;
    }
}
