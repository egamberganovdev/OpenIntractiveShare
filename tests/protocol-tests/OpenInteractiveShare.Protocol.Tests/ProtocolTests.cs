using System.Text.Json;
using OpenInteractiveShare.Protocol;
using Xunit;

namespace OpenInteractiveShare.Protocol.Tests;

public sealed class VideoFrameValidationTests
{
    [Fact]
    public void IsValid_AcceptsAWellFormedFrame()
    {
        Assert.True(VideoFrameCodec.IsValid(1280, 720, 60, 100_000));
        Assert.True(VideoFrameCodec.IsValid(1, 1, 1, 1));
        Assert.True(VideoFrameCodec.IsValid(
            ProtocolConstants.MaxFrameDimension,
            ProtocolConstants.MaxFrameDimension,
            100,
            ProtocolConstants.MaxVideoPayloadBytes - VideoFrameCodec.HeaderSize));
    }

    [Theory]
    [InlineData(0, 720, 60, 1000)]      // zero width
    [InlineData(1280, 0, 60, 1000)]     // zero height
    [InlineData(1280, 720, 0, 1000)]    // quality below range
    [InlineData(1280, 720, 101, 1000)]  // quality above range
    [InlineData(1280, 720, 60, 0)]      // empty payload
    [InlineData(ProtocolConstants.MaxFrameDimension + 1, 720, 60, 1000)]
    [InlineData(1280, 720, 60, ProtocolConstants.MaxVideoPayloadBytes)]
    public void IsValid_RejectsBrokenFrames(int width, int height, int quality, int length)
    {
        Assert.False(VideoFrameCodec.IsValid(width, height, quality, length));
    }
}

public sealed class FrameCodecTests
{
    [Fact]
    public async Task ControlFrame_RoundTrips()
    {
        var request = new PairRequestMessage
        {
            Code = "123456",
            PcName = "Test-PC",
            PcId = "pc-1",
            ClientNonce = "nonce"
        };

        using var stream = new MemoryStream();
        await FrameCodec.WriteControlAsync(stream, request);
        stream.Position = 0;

        WireFrame? frame = await FrameCodec.ReadAsync(stream);
        Assert.NotNull(frame);
        Assert.Equal(FrameType.ControlJson, frame!.Type);
        PairRequestMessage parsed = ProtocolJson.Deserialize<PairRequestMessage>(frame.Payload);
        Assert.Equal("123456", parsed.Code);
        Assert.Equal("Test-PC", parsed.PcName);
    }

    [Fact]
    public async Task VideoFrame_RoundTrips()
    {
        var frame = new JpegFrame(7, 123456, 1920, 1080, 65, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
        using var stream = new MemoryStream();
        await VideoFrameCodec.WriteAsync(stream, frame);
        stream.Position = 0;

        WireFrame? wire = await FrameCodec.ReadAsync(stream);
        Assert.NotNull(wire);
        Assert.Equal(FrameType.VideoJpeg, wire!.Type);
        JpegFrame parsed = VideoFrameCodec.Parse(wire.Payload);
        Assert.Equal(7, parsed.FrameId);
        Assert.Equal(1920, parsed.Width);
        Assert.Equal(1080, parsed.Height);
        Assert.Equal(65, parsed.Quality);
        Assert.Equal(frame.Jpeg, parsed.Jpeg);
    }

    [Fact]
    public async Task CleanEof_ReturnsNull()
    {
        using var stream = new MemoryStream();
        Assert.Null(await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task InvalidLength_IsRejected()
    {
        using var stream = new MemoryStream(new byte[] { 0, 0, 0, 1, 2 });
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task OversizedLength_IsRejected()
    {
        using var stream = new MemoryStream(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF });
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task TruncatedFrame_IsRejected()
    {
        using var stream = new MemoryStream(new byte[] { 0, 0, 0, 5, 2, (byte)'{' });
        await Assert.ThrowsAsync<EndOfStreamException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task UnknownFrameType_IsRejected()
    {
        using var stream = new MemoryStream(new byte[] { 0, 0, 0, 3, 99, 1, 2 });
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(stream));
    }

    [Fact]
    public async Task EmptyPayload_IsRejectedOnWrite()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<ProtocolException>(async () =>
            await FrameCodec.WriteAsync(stream, FrameType.ControlJson, ReadOnlyMemory<byte>.Empty));
    }
}

public sealed class JsonTests
{
    [Fact]
    public void PairResult_RoundTrips_WithCamelCase()
    {
        var result = new PairResultMessage
        {
            Accepted = true,
            SessionId = "abc",
            SessionToken = "secret-token",
            MonitorName = "Android Monitor",
            ProtocolVersion = 1
        };

        byte[] json = ProtocolJson.SerializeToUtf8Bytes(result);
        string text = System.Text.Encoding.UTF8.GetString(json);
        Assert.Contains("\"sessionToken\":\"secret-token\"", text);
        Assert.Contains("\"monitorName\":\"Android Monitor\"", text);

        Assert.True(ProtocolJson.TryGetMessageType(json, out string? type));
        Assert.Equal(MessageTypes.PairResult, type);
        PairResultMessage parsed = ProtocolJson.Deserialize<PairResultMessage>(json);
        Assert.True(parsed.Accepted);
        Assert.Equal("abc", parsed.SessionId);
    }

    [Fact]
    public void Discovery_RoundTrips()
    {
        var response = new DiscoveryResponseMessage
        {
            Name = "Android Monitor",
            Model = "ANDSHARE-X",
            Port = 47821,
            Nonce = "n1",
            TlsFingerprint = "AABB"
        };

        DiscoveryResponseMessage parsed = ProtocolJson.Deserialize<DiscoveryResponseMessage>(
            ProtocolJson.SerializeToUtf8Bytes(response));
        Assert.Equal("Android Monitor", parsed.Name);
        Assert.Equal(47821, parsed.Port);
        Assert.Equal("AABB", parsed.TlsFingerprint);
    }

    [Fact]
    public void MalformedJson_IsRejected()
    {
        Assert.Throws<ProtocolException>(() => ProtocolJson.Deserialize<InputMessage>("{"u8));
        Assert.False(ProtocolJson.TryGetMessageType("not json"u8, out _));
    }

    [Fact]
    public void OversizedControlMessage_IsRejected()
    {
        byte[] payload = new byte[ProtocolConstants.MaxControlPayloadBytes + 1];
        Assert.Throws<ProtocolException>(() => ProtocolJson.Deserialize<InputMessage>(payload));
    }
}

public sealed class ValidationTests
{
    [Theory]
    [InlineData("123456", true)]
    [InlineData("000000", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12a456", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void PairingCode_IsSixDigits(string? code, bool expected)
    {
        Assert.Equal(expected, ProtocolValidator.IsSixDigitCode(code));
    }

    [Fact]
    public void PairRequest_Validates()
    {
        var request = new PairRequestMessage
        {
            Code = "123456",
            PcName = "PC",
            PcId = "id",
            ClientNonce = "nonce"
        };
        Assert.True(ProtocolValidator.ValidatePairRequest(request, out _));

        request.ProtocolVersion = 2;
        Assert.False(ProtocolValidator.ValidatePairRequest(request, out string error));
        Assert.Contains("Protocol", error);
    }

    [Fact]
    public void SessionStart_ValidatesBounds()
    {
        var start = new SessionStartMessage
        {
            SessionId = "session",
            SessionToken = "token",
            Width = 1920,
            Height = 1080,
            FpsCap = 30
        };
        Assert.True(ProtocolValidator.ValidateSessionStart(start, out _));

        start.FpsCap = 120;
        Assert.False(ProtocolValidator.ValidateSessionStart(start, out _));
        start.FpsCap = 30;
        start.Width = 0;
        Assert.False(ProtocolValidator.ValidateSessionStart(start, out _));
    }
}

public sealed class InputPolicyTests
{
    private static InputMessage Event(long seq, string action = InputActions.Move, double x = 0.5, double y = 0.5)
        => new()
        {
            SessionId = "session",
            Seq = seq,
            Action = action,
            X = x,
            Y = y
        };

    [Fact]
    public void ValidInput_IsAccepted()
    {
        var policy = new InputPolicy();
        Assert.True(policy.Evaluate(Event(1), "session", 0).IsAccepted);
        Assert.True(policy.Evaluate(Event(2, InputActions.Click), "session", 10).IsAccepted);
    }

    [Fact]
    public void WrongSession_IsRejected()
    {
        var policy = new InputPolicy();
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(Event(1), "other", 0).Disposition);
    }

    [Fact]
    public void ReplayedSequence_IsRejected()
    {
        var policy = new InputPolicy();
        Assert.True(policy.Evaluate(Event(5), "session", 0).IsAccepted);
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(Event(5), "session", 10).Disposition);
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(Event(4), "session", 20).Disposition);
    }

    [Theory]
    [InlineData(-0.01, 0.5)]
    [InlineData(1.01, 0.5)]
    [InlineData(0.5, double.NaN)]
    [InlineData(0.5, double.PositiveInfinity)]
    public void BadCoordinates_AreRejected(double x, double y)
    {
        var policy = new InputPolicy();
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(Event(1, InputActions.Move, x, y), "session", 0).Disposition);
    }

    [Fact]
    public void UnknownAction_IsRejected()
    {
        var policy = new InputPolicy();
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(Event(1, "explode"), "session", 0).Disposition);
    }

    [Fact]
    public void Flood_IsRateLimited_ButCriticalUpStillPasses()
    {
        var policy = new InputPolicy(ratePerSecond: 10, burst: 10);
        for (int i = 1; i <= 10; i++)
        {
            Assert.True(policy.Evaluate(Event(i), "session", 0).IsAccepted);
        }

        Assert.Equal(InputDisposition.RateLimited, policy.Evaluate(Event(11), "session", 0).Disposition);
        // Sequence 12 is a button-up and must be delivered so the PC cannot stay pressed.
        Assert.True(policy.Evaluate(Event(12, InputActions.Up), "session", 0).IsAccepted);
    }

    [Fact]
    public void ScrollDeltaBounds_AreEnforced()
    {
        var policy = new InputPolicy();
        var scroll = Event(1, InputActions.Scroll);
        scroll.DeltaY = 120;
        Assert.True(policy.Evaluate(scroll, "session", 0).IsAccepted);

        var tooLarge = Event(2, InputActions.Scroll);
        tooLarge.DeltaY = 5000;
        Assert.Equal(InputDisposition.Rejected, policy.Evaluate(tooLarge, "session", 1).Disposition);
    }
}

public sealed class CoordinateMapperTests
{
    [Theory]
    [InlineData(0.0, 0.0, 0, 0)]
    [InlineData(1.0, 1.0, 1919, 1079)]
    [InlineData(0.5, 0.5, 960, 540)]
    public void Maps_1080p(double nx, double ny, int x, int y)
    {
        Assert.Equal((x, y), CoordinateMapper.NormalizedToScreen(nx, ny, new DisplayRect(0, 0, 1920, 1080)));
    }

    [Fact]
    public void Maps_SecondaryDisplayOffset()
    {
        Assert.Equal((3200, 200), CoordinateMapper.NormalizedToScreen(0.5, 0.5, new DisplayRect(2560, 0, 1280, 400)));
    }

    [Fact]
    public void ClampsOutOfRangeValues()
    {
        Assert.Equal((1919, 1079), CoordinateMapper.NormalizedToScreen(2.0, 2.0, new DisplayRect(0, 0, 1920, 1080)));
        Assert.Equal((0, 0), CoordinateMapper.NormalizedToScreen(-1.0, -1.0, new DisplayRect(0, 0, 1920, 1080)));
    }

    [Fact]
    public void RejectsInvalidDisplay()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CoordinateMapper.NormalizedToScreen(0.5, 0.5, new DisplayRect(0, 0, 0, 0)));
    }
}

public sealed class VideoCodecTests
{
    [Fact]
    public void Parse_RejectsShortPayload()
    {
        Assert.Throws<ProtocolException>(() => VideoFrameCodec.Parse(new byte[10]));
    }

    [Fact]
    public void Parse_RejectsBadDimensions()
    {
        byte[] payload = new byte[VideoFrameCodec.HeaderSize + 1];
        payload[16] = 50; // quality
        payload[^1] = 0xFF; // fake JPEG byte
        Assert.Throws<ProtocolException>(() => VideoFrameCodec.Parse(payload));
    }

    [Fact]
    public void Create_RejectsInvalidQuality()
    {
        var frame = new JpegFrame(1, 1, 100, 100, 0, new byte[] { 1 });
        Assert.Throws<ProtocolException>(() => VideoFrameCodec.CreatePayload(frame));
    }
}
