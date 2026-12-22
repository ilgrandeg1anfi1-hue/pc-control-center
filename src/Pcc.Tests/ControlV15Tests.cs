using System.Buffers.Binary;
using System.Text;
using Pcc.Remote.Control;

namespace Pcc.Tests;

public class ControlV15Tests
{
    [Fact]
    public void SequenceGuard_HandlesWrapAroundAndDuplicates()
    {
        Assert.True(BinaryInputProtocol.IsSeqNewer(0, 0, false));
        Assert.True(BinaryInputProtocol.IsSeqNewer(1, 0, true));
        Assert.False(BinaryInputProtocol.IsSeqNewer(0, 0, true));
        Assert.False(BinaryInputProtocol.IsSeqNewer(5, 10, true));
        // Wrap-around across 65535 -> 0 -> 1
        Assert.True(BinaryInputProtocol.IsSeqNewer(0, 65535, true));
        Assert.True(BinaryInputProtocol.IsSeqNewer(2, 65534, true));
        Assert.False(BinaryInputProtocol.IsSeqNewer(65534, 2, true));
    }

    [Fact]
    public void Decode_MouseMoveRel_RoundTrip()
    {
        var buf = new byte[7];
        buf[0] = (byte)InputOpcode.MouseMoveRel;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(1, 2), 42);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(3, 2), -120);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(5, 2), 340);

        Assert.True(BinaryInputProtocol.TryDecode(buf, out var msg));
        Assert.Equal(InputOpcode.MouseMoveRel, msg.Opcode);
        Assert.Equal((ushort)42, msg.Seq);
        Assert.Equal((short)-120, msg.Dx);
        Assert.Equal((short)340, msg.Dy);
    }

    [Fact]
    public void Decode_MouseMoveAbs_RoundTrip()
    {
        var buf = new byte[8];
        buf[0] = (byte)InputOpcode.MouseMoveAbs;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(1, 2), 1000);
        buf[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), 32768);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), 65535);

        Assert.True(BinaryInputProtocol.TryDecode(buf, out var msg));
        Assert.Equal((byte)1, msg.MonitorId);
        Assert.Equal((ushort)32768, msg.X);
        Assert.Equal((ushort)65535, msg.Y);
    }

    [Fact]
    public void Decode_MouseButton_ValidatesBounds()
    {
        Assert.True(BinaryInputProtocol.TryDecode([0x03, 0, 1], out var lDown));
        Assert.Equal((byte)0, lDown.Button);
        Assert.True(lDown.Down);

        Assert.True(BinaryInputProtocol.TryDecode([0x03, 1, 0], out var rUp));
        Assert.Equal((byte)1, rUp.Button);
        Assert.False(rUp.Down);

        Assert.False(BinaryInputProtocol.TryDecode([0x03, 5, 1], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x03, 0, 2], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x03, 0], out _));
    }

    [Fact]
    public void Decode_KeyScancode_And_Unicode_ItalianAndEmoji()
    {
        var sc = new byte[4];
        sc[0] = (byte)InputOpcode.KeyScancode;
        BinaryPrimitives.WriteUInt16LittleEndian(sc.AsSpan(1, 2), 0x1D);
        sc[3] = 0x03; // DOWN | EXTENDED
        Assert.True(BinaryInputProtocol.TryDecode(sc, out var scMsg));
        Assert.Equal((ushort)0x1D, scMsg.Scancode);
        Assert.True(scMsg.Down);
        Assert.True(scMsg.Extended);

        const string sample = "perché, città €100 @#😀";
        var utf16 = Encoding.Unicode.GetBytes(sample);
        var buf = new byte[2 + utf16.Length];
        buf[0] = (byte)InputOpcode.KeyUnicode;
        buf[1] = (byte)(utf16.Length / 2);
        Buffer.BlockCopy(utf16, 0, buf, 2, utf16.Length);

        Assert.True(BinaryInputProtocol.TryDecode(buf, out var uniMsg));
        Assert.Equal(sample, uniMsg.Text);

        var batches = ControlEngine.BuildUnicodeBatches(sample);
        Assert.NotEmpty(batches);
    }

    [Fact]
    public void Decode_TouchFrame_MultiContact()
    {
        var buf = new byte[2 + 2 * 12];
        buf[0] = (byte)InputOpcode.TouchFrame;
        buf[1] = 2;
        // Contact 0: DOWN
        buf[2] = 7;
        buf[3] = (byte)TouchContactState.Down;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), 12000);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), 24000);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8, 2), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10, 2), 18);
        buf[12] = 200;
        // Contact 1: MOVE
        buf[14] = 8;
        buf[15] = (byte)TouchContactState.Move;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(16, 2), 50000);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(18, 2), 40000);

        Assert.True(BinaryInputProtocol.TryDecode(buf, out var msg));
        Assert.NotNull(msg.Contacts);
        Assert.Equal(2, msg.Contacts!.Length);
        Assert.Equal((byte)7, msg.Contacts[0].Id);
        Assert.Equal(TouchContactState.Down, msg.Contacts[0].State);
        Assert.Equal((ushort)12000, msg.Contacts[0].X);
        Assert.Equal((byte)200, msg.Contacts[0].Pressure);
        Assert.Equal((byte)8, msg.Contacts[1].Id);
        Assert.Equal(TouchContactState.Move, msg.Contacts[1].State);
    }

    [Fact]
    public void Decode_FuzzTruncatedAndOversized_NeverThrows()
    {
        Assert.False(BinaryInputProtocol.TryDecode([], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0xFF, 0x01, 0x02], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x01, 0x00, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x02, 0x00, 0x00, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x04, 0x00, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x10, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x11, 121], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x11, 5, 0x41, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x20, 11], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x20, 2, 0x01, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x30, 0x00], out _));
        Assert.False(BinaryInputProtocol.TryDecode([0x30, 0x99], out _));
    }

    [Fact]
    public void Encode_HostCursorState_FormatMatchesSpec()
    {
        var pkt = BinaryInputProtocol.EncodeHostCursorState(77, true, 2, 11111, 44444, 1);
        Assert.Equal(10, pkt.Length);
        Assert.Equal((byte)0x40, pkt[0]);
        Assert.Equal((ushort)77, BinaryPrimitives.ReadUInt16LittleEndian(pkt.AsSpan(1, 2)));
        Assert.Equal((byte)1, pkt[3]);
        Assert.Equal((byte)2, pkt[4]);
        Assert.Equal((ushort)11111, BinaryPrimitives.ReadUInt16LittleEndian(pkt.AsSpan(5, 2)));
        Assert.Equal((ushort)44444, BinaryPrimitives.ReadUInt16LittleEndian(pkt.AsSpan(7, 2)));
        Assert.Equal((byte)1, pkt[9]);
    }
}
