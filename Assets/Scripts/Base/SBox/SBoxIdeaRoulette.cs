using System;
using Hal;

namespace SBoxApi
{
/// <summary>Read-only board metadata; success does not mean play is enabled.</summary>
public sealed class SBoxRouletteHello
{
    public int Result { get; internal set; }
    public ulong RequestId { get; internal set; }
    public int MathRevision { get; internal set; }
    public int Profile { get; internal set; }
    public int Capabilities { get; internal set; }
    public int PlayerIndex { get; internal set; }
    public uint CoinValue { get; internal set; }
    public uint LedgerCredit { get; internal set; }
    /// <summary>Authoritative player credits, used directly for betting.</summary>
    public uint CreditUnits
    {
        get {
            return LedgerCredit;
        }
    }
    public int MaximumSpotBet { get; internal set; }
    public int MaximumTotalBet { get; internal set; }
    public int RecordCount { get; internal set; }
    public bool BusinessSessionReady { get; internal set; }
}

/// <summary>Versioned signed-int wire layout; all 32-bit patterns are retained.</summary>
public static class SBoxRouletteWire
{
    public const int HelloCommand = 20100;
    public const int Version = 1;
    public const int RequestWords = 4;
    public const int ReplyWords = 14;

    public static int[] HelloRequest(ulong requestId, int profile)
    {
        if (requestId == 0)
            throw new ArgumentOutOfRangeException("requestId");
        if (profile != 89 && profile != 93 && profile != 97)
            throw new ArgumentOutOfRangeException("profile");
        return new[] { Version, unchecked((int)requestId), unchecked((int)(requestId >> 32)),
                       profile };
    }

    public static bool TryDecodeHello(int[] words, out SBoxRouletteHello hello)
    {
        hello = null;
        if (words == null || words.Length != ReplyWords || words[1] != Version)
            return false;
        ulong id = unchecked((uint)words[2]) | ((ulong)unchecked((uint)words[3]) << 32);
        if (id == 0)
            return false;
        if (words[0] == 0 &&
            ((words[5] != 89 && words[5] != 93 && words[5] != 97) || words[4] != 1 ||
             words[6] != 1 || words[7] != 0 || words[10] < 1 || words[11] < words[10] ||
             words[12] != 157 || (words[13] != 0 && words[13] != 1)))
            return false;
        hello = new SBoxRouletteHello { Result = words[0],
                                        RequestId = id,
                                        MathRevision = words[4],
                                        Profile = words[5],
                                        Capabilities = words[6],
                                        PlayerIndex = words[7],
                                        CoinValue = unchecked((uint)words[8]),
                                        LedgerCredit = unchecked((uint)words[9]),
                                        MaximumSpotBet = words[10],
                                        MaximumTotalBet = words[11],
                                        RecordCount = words[12],
                                        BusinessSessionReady = words[0] == 0 && words[13] == 1 };
        return true;
    }
}

public partial class SBoxIdea
{
    private static ulong rouletteHelloSequence;
    private static ulong rouletteHelloPending;
    private static int rouletteHelloProfile;
    public static event Action<SBoxRouletteHello> RouletteHelloReceived;

    /// <summary>
    /// Send one read-only 20100 request. Returns its correlation ID, or zero
    /// if a request is already pending. No debit, draw or settlement occurs.
    /// </summary>
    public static ulong RouletteGetHello(int profile)
    {
        if (rouletteHelloPending != 0)
            return 0;
        ulong id = unchecked(rouletteHelloSequence + 1);
        if (id == 0)
            id = 1;
        int[] words = SBoxRouletteWire.HelloRequest(id, profile);
        SBoxPacket packet = new SBoxPacket(SBoxRouletteWire.HelloCommand, 1, 2, words.Length);
        packet.data = words;
        SBoxIOEvent.AddListener(packet.cmd, RouletteHelloR);
        rouletteHelloSequence = id;
        rouletteHelloPending = id;
        rouletteHelloProfile = profile;
        try
        {
            if (!SBoxIOStream.Write(packet))
            {
                rouletteHelloPending = 0;
                return 0;
            }
        }
        catch
        {
            rouletteHelloPending = 0;
            throw;
        }
        return id;
    }

    /// <summary>Abandon only this read-only wait; delayed replies are ignored.</summary>
    public static void RouletteCancelHelloWait()
    {
        rouletteHelloPending = 0;
    }

    private static void RouletteHelloR(SBoxPacket packet)
    {
        SBoxRouletteHello hello;
        if (packet == null || packet.cmd != SBoxRouletteWire.HelloCommand || packet.source != 2 ||
            packet.target != 1 || !SBoxRouletteWire.TryDecodeHello(packet.data, out hello) ||
            hello.RequestId != rouletteHelloPending || hello.Profile != rouletteHelloProfile)
            return;
        rouletteHelloPending = 0;
        Action<SBoxRouletteHello> handler = RouletteHelloReceived;
        if (handler != null)
            handler(hello);
    }
}
}
