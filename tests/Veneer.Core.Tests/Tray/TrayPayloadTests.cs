using System.Buffers.Binary;
using System.Text;
using Veneer.Core.Tray;

namespace Veneer.Core.Tests.Tray;

public class TrayPayloadTests
{
    // What Shell_NotifyIcon sends on build 26300: signature, NIM_ message, then NOTIFYICONDATAW with 32-bit handles.
    internal static byte[] Payload(uint nim, uint flags, uint window = 0x60462, uint id = 7, uint callback = 0x8001,
        string? tip = null, uint state = 0, uint mask = 0, uint version = 0, Guid? guid = null, int size = 1484, uint signature = TrayPayload.Signature)
    {
        var data = new byte[size];
        void U32(int at, uint v)
        {
            if (at + 4 <= data.Length)
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), v);
        }

        U32(0, signature);
        U32(4, nim);
        const int n = 8;
        U32(n, 956);
        U32(n + 4, window);
        U32(n + 8, id);
        U32(n + 12, flags);
        U32(n + 16, callback);
        if (tip is not null && n + 24 + 256 <= data.Length)
            Encoding.Unicode.GetBytes(tip).AsSpan(0, Math.Min(tip.Length, 128) * 2).CopyTo(data.AsSpan(n + 24));
        U32(n + 280, state);
        U32(n + 284, mask);
        U32(n + 800, version);
        if (guid is { } g && n + 952 <= data.Length)
            g.TryWriteBytes(data.AsSpan(n + 936));
        return data;
    }

    [Fact]
    public void Add_with_tip_icon_and_message_is_read()
    {
        var r = TrayPayload.Parse(Payload(0, 0x7, tip: "TrayHost own icon"))!;
        Assert.Equal(TrayCommand.Add, r.Command);
        Assert.Equal(0x60462u, r.Window);
        Assert.Equal(7u, r.Id);
        Assert.Equal(0x8001u, r.CallbackMessage);
        Assert.Equal("TrayHost own icon", r.Tip);
        Assert.Equal("60462/7", r.Key);
    }

    [Fact]
    public void Tip_and_message_need_their_flags()
    {
        var r = TrayPayload.Parse(Payload(1, 0x2, tip: "ignored"))!;
        Assert.Null(r.Tip);
        Assert.Equal(0u, r.CallbackMessage);
    }

    [Fact]
    public void Guid_icon_key_is_the_guid()
    {
        var r = TrayPayload.Parse(Payload(0, 0x27, guid: new Guid("699e423d-73da-42ba-b94e-881ff8672467")))!;
        Assert.Equal("699e423d-73da-42ba-b94e-881ff8672467", r.Key);
    }

    [Fact]
    public void Set_version_reads_version_4() =>
        Assert.Equal(4u, TrayPayload.Parse(Payload(4, 0, version: 4))!.Version);

    [Fact]
    public void Hidden_state_needs_the_mask()
    {
        Assert.True(TrayPayload.Parse(Payload(1, 0x8, state: 1, mask: 1))!.Hidden);
        Assert.Null(TrayPayload.Parse(Payload(1, 0x8, state: 1, mask: 0))!.Hidden);
        Assert.False(TrayPayload.Parse(Payload(1, 0x8, state: 0, mask: 1))!.Hidden);
    }

    [Theory]
    [InlineData(0u, 0)]
    [InlineData(0u, 7)]
    [InlineData(0u, 100)]
    [InlineData(0x20u, 951)]
    public void Short_payloads_are_rejected(uint flags, int size) =>
        Assert.Null(TrayPayload.Parse(Payload(0, flags, size: size)));

    [Fact]
    public void Wrong_signature_is_rejected() =>
        Assert.Null(TrayPayload.Parse(Payload(0, 0x7, signature: 0x12345678)));

    [Fact]
    public void Unknown_command_is_rejected() =>
        Assert.Null(TrayPayload.Parse(Payload(9, 0x7)));

    [Fact]
    public void Tip_without_terminator_stops_at_128_chars()
    {
        var data = Payload(0, 0x4);
        Encoding.Unicode.GetBytes(new string('x', 140)).CopyTo(data.AsSpan(8 + 24)); // runs into the next field
        Assert.Equal(128, TrayPayload.Parse(data)!.Tip!.Length);
    }
}
