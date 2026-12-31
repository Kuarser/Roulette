using System;
using System.Collections.Generic;

namespace RouletteDeluxe
{
    internal enum BallyMeterFrameState
    {
        Ok = 0,
        BadLength = 1,
        NonZeroStatus = 2,
        BadMask = 3,
        StaleAge = 4
    }

    internal enum BallyCardStatusSource
    {
        None = 0,
        LivePacket = 1,
        SdkCache = 2
    }

    // Verified 20016 shape from SBoxIdea.GetAccountR: one result word followed
    // by eight player records of eight words. DelayBets/DelayWins and other
    // player counts are not accepted here until the card reply is verified.
    internal sealed class BallyCardPlayerAccount
    {
        public long CoinIn, CoinOut, ScoreIn, ScoreOut, Credit, Bets, Wins;
    }

    internal sealed class BallyCardAccountTotals
    {
        public long CoinIn, CoinOut, ScoreIn, ScoreOut, Credit, Bets, Wins;
        public int ActivePlayers;
        // Bit positions follow the 20016 value fields; balance (4) is never a delta.
        public int InvalidPeriodFields;
        public bool PeriodDeltaApplied { get { return InvalidPeriodFields == 0; } }
        public bool HasField(int index) { return (InvalidPeriodFields & (1 << index)) == 0; }
        public bool HasWagerPair { get { return HasField(5) && HasField(6); } }
        public string PeriodUnavailableReason = "";
    }

    internal sealed class BallyCardMeterSnapshot
    {
        public BallyMeterFrameState State;
        public int RawStatus;
        public uint ValidMaskLow;
        public uint ValidMaskHigh;
        public uint MaxAgeMs;
        public readonly ulong[] Values = new ulong[40];
        public readonly bool[] Valid = new bool[40];
        public int ValidCount;
        public string Error = "";

        public bool ValuesEnabled
        {
            get { return State == BallyMeterFrameState.Ok; }
        }
    }

    // Pure protocol/refresh rules shared by the runtime and offline behavior
    // tests. No Unity or SBox SDK dependency so the tests compile the exact
    // production logic instead of a copy.
    internal static class BallyCardSnapshotRules
    {
        public const int StatusCommand = 20001;
        public const int AccountCommand = 20016;
        public const int MeterCommand = 20509;
        public const int VersionCommand = 54;

        // 20016: 1 result word + 8 players * 8 words = 65 words.
        public const int AccountReplyLength = 65;
        public const int AccountPlayerCount = 8;
        public const int AccountPlayerWords = 8;

        // 20001: 8 header words + N players * 6 words (SBoxIdea.MessageR).
        public const int StatusHeaderWords = 8;
        public const int StatusPlayerWords = 6;

        // 20509: status + low mask + high mask + maxAgeMs + 40 * (low, high).
        public const int MeterReplyLength = 84;
        public const int MeterHeaderWords = 4;
        public const int MeterCount = 40;

        // D1 requires a 20016 reply that stops for more than 3 s to expire.
        // The card status uses the existing 3 s freshness contract as well.
        public const float AccountFreshSeconds = 3f;
        public const float StatusFreshSeconds = 3f;

        // 20509 is polled every 2 s. 4 s equals two poll periods, so one
        // missed reply is tolerated before displayed meter values expire.
        public const float MeterFreshSeconds = 4f;
        // maxAgeMs is the device-reported age of the oldest valid meter in
        // this reply. Use the same 4 s budget as the receive-age threshold.
        public const uint MeterMaxAgeMs = 4000u;

        // Table C-7 meter slots already verified by the machine-meter
        // integration: 0/1/5/7 plus the nine USD bill-denomination counters
        // at 19..27. Their values are lifetime bill counts, not currency
        // amounts; period deltas only come from a local Clear Period baseline.
        public static readonly int[] BillSlotIndexes = { 19, 20, 21, 22, 23, 24, 25, 26, 27 };
        public static readonly int[] BillDenominationUsd = { 1, 2, 5, 10, 20, 50, 100, 200, 500 };

        public static bool TryValidateAccountReply(int[] data)
        {
            return data != null && data.Length == AccountReplyLength && data[0] == 0;
        }

        public static string AccountReplyError(int[] data)
        {
            if (data == null) return "20016 data missing";
            if (data.Length != AccountReplyLength)
                return "20016 length=" + data.Length + " expected=" + AccountReplyLength;
            if (data[0] != 0) return "20016 result=" + data[0];
            return "";
        }

        public static int AccountSignature(int[] data)
        {
            int signature = 17;
            for (int i = 0; i < data.Length; ++i)
                signature = unchecked(signature * 31 + data[i]);
            return signature;
        }

        public static bool TryValidateStatusReply(int[] data)
        {
            if (data == null || data.Length < StatusHeaderWords) return false;
            return ((data.Length - StatusHeaderWords) % StatusPlayerWords) == 0;
        }

        // Strict 20509 parsing: exact 84 words, result status, 40-bit valid
        // mask (reserved mask bits 8..31 in word 2 rejected), maxAgeMs bound,
        // and uint64 low/high reconstruction. Unknown status stays raw and
        // never enables values; no cause is guessed for -2 or other codes.
        public static BallyMeterFrameState ParseMeterFrame(int[] data, out BallyCardMeterSnapshot snapshot)
        {
            snapshot = new BallyCardMeterSnapshot();
            if (data == null || data.Length != MeterReplyLength)
            {
                snapshot.RawStatus = data != null && data.Length > 0 ? data[0] : int.MinValue;
                snapshot.State = BallyMeterFrameState.BadLength;
                snapshot.Error = "20509 length=" + (data == null ? 0 : data.Length) +
                    " expected=" + MeterReplyLength;
                return snapshot.State;
            }

            snapshot.RawStatus = data[0];
            snapshot.ValidMaskLow = unchecked((uint)data[1]);
            snapshot.ValidMaskHigh = unchecked((uint)data[2]);
            snapshot.MaxAgeMs = unchecked((uint)data[3]);
            for (int i = 0; i < MeterCount; ++i)
            {
                int offset = MeterHeaderWords + i * 2;
                ulong low = unchecked((uint)data[offset]);
                ulong high = unchecked((uint)data[offset + 1]);
                snapshot.Values[i] = low | (high << 32);
            }

            if (snapshot.RawStatus != 0)
            {
                snapshot.State = BallyMeterFrameState.NonZeroStatus;
                snapshot.Error = "20509 status=" + snapshot.RawStatus;
                return snapshot.State;
            }

            if ((snapshot.ValidMaskHigh & ~0xFFu) != 0u)
            {
                snapshot.State = BallyMeterFrameState.BadMask;
                snapshot.Error = "20509 valid mask high reserved bits 0x" +
                    snapshot.ValidMaskHigh.ToString("X8");
                return snapshot.State;
            }

            int validCount = 0;
            for (int i = 0; i < MeterCount; ++i)
            {
                bool valid = i < 32
                    ? (snapshot.ValidMaskLow & (1u << i)) != 0u
                    : (snapshot.ValidMaskHigh & (1u << (i - 32))) != 0u;
                snapshot.Valid[i] = valid;
                if (valid) validCount++;
            }
            snapshot.ValidCount = validCount;

            if (snapshot.MaxAgeMs > MeterMaxAgeMs)
            {
                // Still a valid 84-word reply, but its oldest valid meter is
                // older than the display budget, so values stay disabled.
                snapshot.State = BallyMeterFrameState.StaleAge;
                snapshot.Error = "20509 data age " + snapshot.MaxAgeMs +
                    " ms exceeds " + MeterMaxAgeMs + " ms";
                return snapshot.State;
            }

            snapshot.State = BallyMeterFrameState.Ok;
            return snapshot.State;
        }
    }

    internal sealed class BallyCardAccountState
    {
        private readonly List<BallyCardPlayerAccount> players = new List<BallyCardPlayerAccount>();
        public bool Available { get; private set; }
        public float ReceivedAt { get; private set; }
        public int Signature { get; private set; }
        public int AcceptedFrames { get; private set; }
        public int DistinctFrames { get; private set; }
        public bool HadFresh { get; private set; }
        public IList<BallyCardPlayerAccount> Players { get { return players; } }

        public BallyCardAccountState()
        {
            Clear();
        }

        public void Clear()
        {
            players.Clear();
            Available = false;
            ReceivedAt = -10f;
            Signature = 0;
            HadFresh = false;
            AcceptedFrames = 0;
            DistinctFrames = 0;
        }

        public bool IsFresh(float now)
        {
            return Available && now - ReceivedAt <= BallyCardSnapshotRules.AccountFreshSeconds;
        }

        // Returns true when the UI should redraw: content changed, first
        // accept, or the same packet arriving after the snapshot expired.
        public bool TryAccept(int[] data, float now, out string error)
        {
            error = BallyCardSnapshotRules.AccountReplyError(data);
            if (error.Length != 0) return false;

            bool wasFresh = IsFresh(now);
            bool firstFrame = AcceptedFrames == 0;
            int signature = BallyCardSnapshotRules.AccountSignature(data);
            players.Clear();
            for (int p = 0; p < BallyCardSnapshotRules.AccountPlayerCount; ++p)
            {
                int b = 1 + p * BallyCardSnapshotRules.AccountPlayerWords;
                players.Add(new BallyCardPlayerAccount
                {
                    CoinIn = unchecked((uint)data[b + 1]),
                    CoinOut = unchecked((uint)data[b + 2]),
                    ScoreIn = unchecked((uint)data[b + 3]),
                    ScoreOut = unchecked((uint)data[b + 4]),
                    Credit = unchecked((uint)data[b + 5]),
                    Bets = unchecked((uint)data[b + 6]),
                    Wins = unchecked((uint)data[b + 7])
                });
            }

            bool signatureChanged = signature != Signature;
            Available = true;
            ReceivedAt = now;
            AcceptedFrames++;
            if (firstFrame || signatureChanged) DistinctFrames++;
            Signature = signature;
            HadFresh = IsFresh(now);
            return !wasFresh || signatureChanged;
        }

        public bool ObserveFreshness(float now)
        {
            bool fresh = IsFresh(now);
            bool changed = HadFresh != fresh;
            HadFresh = fresh;
            return changed;
        }
    }

    internal sealed class BallyCardStatusState
    {
        public BallyCardStatusSource Source { get; private set; }
        public bool Available { get; private set; }
        public float ReceivedAt { get; private set; }
        public bool HadFresh { get; private set; }
        public int Raw { get; private set; }
        public int PrinterState { get; private set; }
        public int Jackpot { get; private set; }
        public int RemainMinute { get; private set; }
        public int WinLockBalance { get; private set; }
        public int PlayerCount { get; private set; }
        public int PlayerId { get; private set; }
        public int PlayerScore { get; private set; }
        public int PlayerWins { get; private set; }
        public int PlayerMaxScore { get; private set; }
        public int PlayerBoxPoints { get; private set; }
        public int AcceptedLiveFrames { get; private set; }

        public BallyCardStatusState()
        {
            Clear();
        }

        public void Clear()
        {
            Source = BallyCardStatusSource.None;
            Available = false;
            ReceivedAt = -10f;
            HadFresh = false;
            Raw = PrinterState = Jackpot = RemainMinute = WinLockBalance = PlayerCount = 0;
            PlayerId = -1;
            PlayerScore = PlayerWins = PlayerMaxScore = PlayerBoxPoints = 0;
            AcceptedLiveFrames = 0;
        }

        public bool IsCache
        {
            get { return Available && Source == BallyCardStatusSource.SdkCache; }
        }

        public bool IsFresh(float now)
        {
            // Only a real 20001 reply carries a local receive timestamp. A
            // mirror read from SBoxIdea has no SDK timestamp and can never be
            // presented as fresh, nor can polling the cache extend validity.
            return Available && Source == BallyCardStatusSource.LivePacket &&
                now - ReceivedAt <= BallyCardSnapshotRules.StatusFreshSeconds;
        }

        public bool TryAcceptLive(int[] data, float now, out string error)
        {
            error = "";
            if (!BallyCardSnapshotRules.TryValidateStatusReply(data))
            {
                error = "20001 length=" + (data == null ? 0 : data.Length) +
                    " expected=8+6*N";
                return false;
            }

            bool wasFresh = IsFresh(now);
            bool wasCache = IsCache;
            int oldRaw = Raw;
            int oldPrinter = PrinterState;
            int oldJackpot = Jackpot;
            int oldRemain = RemainMinute;
            int oldWinLock = WinLockBalance;
            int oldPlayers = PlayerCount;

            Raw = data[0];
            PrinterState = data[1] & 0xff;
            Jackpot = data[2];
            RemainMinute = data[3];
            WinLockBalance = data[4];
            PlayerCount = Math.Max(0, (data.Length - BallyCardSnapshotRules.StatusHeaderWords) /
                BallyCardSnapshotRules.StatusPlayerWords);
            if (data.Length >= 14)
            {
                PlayerId = data[8];
                PlayerScore = data[9];
                PlayerWins = data[10];
                PlayerMaxScore = data[11];
                PlayerBoxPoints = data[12];
            }
            else
            {
                PlayerId = -1;
                PlayerScore = PlayerWins = PlayerMaxScore = PlayerBoxPoints = 0;
            }

            Source = BallyCardStatusSource.LivePacket;
            Available = true;
            ReceivedAt = now;
            AcceptedLiveFrames++;
            HadFresh = IsFresh(now);
            return !wasFresh || wasCache || oldRaw != Raw || oldPrinter != PrinterState ||
                oldJackpot != Jackpot || oldRemain != RemainMinute ||
                oldWinLock != WinLockBalance || oldPlayers != PlayerCount;
        }

        // Mirrors the public SBoxIdea snapshot in normal hardware mode. The
        // SDK exposes no receive timestamp, so this is explicitly cache state
        // and does not touch ReceivedAt or extend any freshness window.
        public bool AcceptSdkCache(int raw, int printerState, int jackpot, int remainMinute,
            int winLockBalance, int playerCount)
        {
            bool changed = !Available || Source != BallyCardStatusSource.SdkCache ||
                Raw != raw || PrinterState != printerState || Jackpot != jackpot ||
                RemainMinute != remainMinute || WinLockBalance != winLockBalance ||
                PlayerCount != playerCount;
            Source = BallyCardStatusSource.SdkCache;
            Available = true;
            ReceivedAt = -10f;
            HadFresh = false;
            Raw = raw;
            PrinterState = printerState;
            Jackpot = jackpot;
            RemainMinute = remainMinute;
            WinLockBalance = winLockBalance;
            PlayerCount = playerCount;
            PlayerId = -1;
            PlayerScore = PlayerWins = PlayerMaxScore = PlayerBoxPoints = 0;
            return changed;
        }

        public bool MarkUnavailable()
        {
            bool changed = Available || Source != BallyCardStatusSource.None || HadFresh;
            Source = BallyCardStatusSource.None;
            Available = false;
            ReceivedAt = -10f;
            HadFresh = false;
            return changed;
        }

        public bool ObserveFreshness(float now)
        {
            bool fresh = IsFresh(now);
            bool changed = HadFresh != fresh;
            HadFresh = fresh;
            return changed;
        }
    }

    internal static class BallyCardStatusRules
    {
        public static string DescribeSource(BallyCardStatusState state, float now)
        {
            if (state == null || !state.Available) return "20001 unavailable";
            if (state.Source == BallyCardStatusSource.SdkCache)
                return "20001 SBoxIdea cache (no SDK receive time; freshness unknown)";
            if (state.IsFresh(now)) return "20001 live reply (fresh)";
            if (state.Source == BallyCardStatusSource.LivePacket) return "20001 stale";
            return "20001 unavailable";
        }
    }

    internal sealed class BallyCardMeterState
    {
        private BallyCardMeterSnapshot snapshot;
        private int[] lastRawFrame;
        public BallyCardMeterSnapshot Snapshot { get { return snapshot; } }
        public bool HasSnapshot { get { return snapshot != null; } }
        public float ReceivedAt { get; private set; }
        public bool HadFresh { get; private set; }
        public int AcceptedFrames { get; private set; }
        public int DistinctFrames { get; private set; }
        public int DuplicateFrames { get; private set; }
        public bool LastFrameDuplicate { get; private set; }
        public string LastError { get; private set; }

        public BallyCardMeterState()
        {
            Clear();
        }

        public void Clear()
        {
            snapshot = null;
            lastRawFrame = null;
            ReceivedAt = -10f;
            HadFresh = false;
            AcceptedFrames = 0;
            DistinctFrames = 0;
            DuplicateFrames = 0;
            LastFrameDuplicate = false;
            LastError = "";
        }

        public bool HasRecentReply(float now)
        {
            return snapshot != null && now - ReceivedAt <= BallyCardSnapshotRules.MeterFreshSeconds;
        }

        public bool IsFresh(float now)
        {
            return HasRecentReply(now);
        }

        public bool ValuesAvailable(float now)
        {
            return HasRecentReply(now) && snapshot != null && snapshot.ValuesEnabled;
        }

        private static bool SameFrame(int[] left, int[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; ++i)
                if (left[i] != right[i]) return false;
            return true;
        }

        // Accepts a 20509 reply for display. Exact-84 invalid frames are
        // rejected without replacing the previous snapshot. Duplicate poll
        // replies refresh receipt freshness but are not new events; this
        // read-only state has no ledger write path at all.
        public bool TryAcceptFrame(int[] data, float now, out string error)
        {
            LastFrameDuplicate = false;
            BallyCardMeterSnapshot parsed;
            BallyMeterFrameState state = BallyCardSnapshotRules.ParseMeterFrame(data, out parsed);
            parsed.State = state;

            if (state == BallyMeterFrameState.BadLength)
            {
                LastError = parsed.Error;
                error = LastError;
                return false;
            }

            bool wasRecent = HasRecentReply(now);
            bool duplicate = SameFrame(lastRawFrame, data);
            bool sameState = snapshot != null && snapshot.State == state &&
                snapshot.RawStatus == parsed.RawStatus &&
                snapshot.ValidMaskLow == parsed.ValidMaskLow &&
                snapshot.ValidMaskHigh == parsed.ValidMaskHigh &&
                snapshot.MaxAgeMs == parsed.MaxAgeMs;
            if (duplicate)
            {
                DuplicateFrames++;
                LastFrameDuplicate = true;
            }
            else
            {
                DistinctFrames++;
            }

            int[] copy = new int[data.Length];
            Array.Copy(data, copy, data.Length);
            lastRawFrame = copy;
            snapshot = parsed;
            ReceivedAt = now;
            AcceptedFrames++;
            LastError = parsed.Error ?? "";
            HadFresh = HasRecentReply(now);
            error = null;
            return !wasRecent || !duplicate || !sameState;
        }

        public bool ObserveFreshness(float now)
        {
            bool fresh = HasRecentReply(now);
            bool changed = HadFresh != fresh;
            HadFresh = fresh;
            return changed;
        }

        public bool TryGetMeter(int index, float now, out ulong value)
        {
            value = 0UL;
            if (!ValuesAvailable(now) || index < 0 || index >= BallyCardSnapshotRules.MeterCount)
                return false;
            BallyCardMeterSnapshot current = snapshot;
            if (current == null || !current.ValuesEnabled || !current.Valid[index]) return false;
            value = current.Values[index];
            return true;
        }
    }

    internal static class BallyCardMeterRules
    {
        public static string DescribeStatus(BallyCardMeterState state, float now, bool linkAvailable)
        {
            if (state == null || state.Snapshot == null)
                return linkAvailable ? "20509 awaiting reply" : "20509 link offline";
            if (!state.HasRecentReply(now))
                return "20509 stale · last status=" + state.Snapshot.RawStatus;
            BallyCardMeterSnapshot snapshot = state.Snapshot;
            switch (snapshot.State)
            {
                case BallyMeterFrameState.NonZeroStatus:
                    // Unknown status is shown as its raw code only; the UI must
                    // not invent a cause for -2 or any other value.
                    return "20509 status=" + snapshot.RawStatus + " · no readable values";
                case BallyMeterFrameState.BadMask:
                    return "20509 status=0 · invalid valid mask high=0x" +
                        snapshot.ValidMaskHigh.ToString("X8") + " · no readable values";
                case BallyMeterFrameState.StaleAge:
                    return "20509 data stale · maxAgeMs=" + snapshot.MaxAgeMs +
                        " > " + BallyCardSnapshotRules.MeterMaxAgeMs + " · no readable values";
                case BallyMeterFrameState.Ok:
                    return "20509 status=0 · valid " + snapshot.ValidCount + "/40";
                default:
                    return "20509 invalid: " + (snapshot.Error ?? "unknown frame state");
            }
        }

        public static BallyBillMeterReport BuildBillReport(BallyCardMeterState state, float now,
            ulong[] baselineValues, bool[] baselineValid)
        {
            var report = new BallyBillMeterReport();
            // No cash-box clear/stacker inventory event exists in the verified
            // protocol. Lifetime counters are cumulative bill-in, never a
            // claim of what is physically in the stacker.
            report.InventoryAvailable = false;
            report.InventoryReason = "unavailable: no cash-box clear/stacker inventory data";
            if (state == null || state.Snapshot == null)
            {
                report.MeterUnavailableReason = "20509 awaiting reply";
                report.CumulativeUnavailableReason = report.MeterUnavailableReason;
                report.PeriodUnavailableReason = report.MeterUnavailableReason;
                return report;
            }
            if (!state.HasRecentReply(now))
            {
                report.MeterUnavailableReason = "20509 stale · last status=" +
                    state.Snapshot.RawStatus;
                report.CumulativeUnavailableReason = report.MeterUnavailableReason;
                report.PeriodUnavailableReason = report.MeterUnavailableReason;
                return report;
            }
            BallyCardMeterSnapshot snapshot = state.Snapshot;
            if (snapshot.State != BallyMeterFrameState.Ok || !snapshot.ValuesEnabled)
            {
                report.MeterUnavailableReason = snapshot.State == BallyMeterFrameState.NonZeroStatus
                    ? "20509 status=" + snapshot.RawStatus + " · no readable values"
                    : snapshot.Error;
                report.CumulativeUnavailableReason = report.MeterUnavailableReason;
                report.PeriodUnavailableReason = report.MeterUnavailableReason;
                return report;
            }

            report.MeterAvailable = true;
            decimal totalCount = 0m, totalUsd = 0m;
            decimal deltaCount = 0m, deltaUsd = 0m;
            bool baselinePresent = baselineValues != null && baselineValid != null &&
                baselineValues.Length >= BallyCardSnapshotRules.BillSlotIndexes.Length &&
                baselineValid.Length >= BallyCardSnapshotRules.BillSlotIndexes.Length;
            bool baselineOk = baselinePresent;
            bool rollback = false;

            for (int i = 0; i < BallyCardSnapshotRules.BillSlotIndexes.Length; ++i)
            {
                int slot = BallyCardSnapshotRules.BillSlotIndexes[i];
                bool valid = snapshot.Valid[slot];
                report.SlotValid[i] = valid;
                if (!valid) continue;
                ulong count = snapshot.Values[slot];
                report.Counts[i] = count;
                report.ValidSlots++;
                decimal denomination = BallyCardSnapshotRules.BillDenominationUsd[i];
                totalCount += count;
                totalUsd += count * denomination;
                if (baselinePresent && baselineValid[i] && count >= baselineValues[i])
                {
                    decimal delta = count - baselineValues[i];
                    deltaCount += delta;
                    deltaUsd += delta * denomination;
                }
                else
                {
                    baselineOk = false;
                    if (baselinePresent && baselineValid[i] && count < baselineValues[i]) rollback = true;
                }
            }

            report.AnyValid = report.ValidSlots > 0;
            report.IncompleteSlots = BallyCardSnapshotRules.BillSlotIndexes.Length - report.ValidSlots;
            report.Complete = report.ValidSlots == BallyCardSnapshotRules.BillSlotIndexes.Length;

            if (report.Complete)
            {
                report.CumulativeAvailable = true;
                report.CumulativeCount = totalCount;
                report.CumulativeAmountUsd = totalUsd;
            }
            else
            {
                report.CumulativeUnavailableReason = "incomplete: " + report.ValidSlots +
                    "/9 bill slots valid";
            }

            if (!report.Complete)
            {
                report.PeriodUnavailableReason = "incomplete: " + report.ValidSlots +
                    "/9 bill slots valid";
            }
            else if (!baselinePresent)
            {
                report.PeriodUnavailableReason = "no Clear Period baseline";
            }
            else if (!baselineOk)
            {
                report.PeriodUnavailableReason = rollback
                    ? "counter rollback against baseline" : "baseline invalid or missing";
            }
            else
            {
                report.PeriodAvailable = true;
                report.PeriodCount = deltaCount;
                report.PeriodAmountUsd = deltaUsd;
            }

            return report;
        }
    }

    internal sealed class BallyBillMeterReport
    {
        public bool MeterAvailable;
        public string MeterUnavailableReason = "";
        public bool AnyValid;
        public int ValidSlots;
        public int IncompleteSlots;
        public bool Complete;
        public readonly ulong[] Counts = new ulong[9];
        public readonly bool[] SlotValid = new bool[9];

        public bool CumulativeAvailable;
        public decimal CumulativeCount;
        public decimal CumulativeAmountUsd;
        public string CumulativeUnavailableReason = "";

        public bool PeriodAvailable;
        public decimal PeriodCount;
        public decimal PeriodAmountUsd;
        public string PeriodUnavailableReason = "";

        public bool InventoryAvailable;
        public string InventoryReason = "";
    }

    internal static class BallyCardChannelRules
    {
        // Skip mode bypasses Load's SBox.Init/SBoxIdea.Init, so no legacy
        // listener owns 20001/54 and the Bally backend may claim them once.
        // In normal hardware mode SBoxIdea/Load own both and we never compete.
        public static bool BackendOwnsLegacyListeners(bool devSkip)
        {
            return devSkip;
        }

        public static bool EnsureLegacyListener(bool devSkip, ref bool registered, Func<bool> tryAdd)
        {
            if (!devSkip || registered) return false;
            bool added = tryAdd != null && tryAdd();
            registered = added;
            return added;
        }

        // Page ownership of the read-only polls. Bill Accounting shares the
        // 20509 poller; only Game Master/Period (and Clear Period) own 20016.
        public static bool OwnsMeter20509(string leaf)
        {
            return leaf == "Master Accounting" || leaf == "Period Accounting" ||
                leaf == "Hard Meter Setup" || leaf == "Clear Period Accounting" ||
                leaf == "Bill Accounting";
        }

        public static bool OwnsAccount20016(string leaf)
        {
            return leaf == "Game Master" || leaf == "Game Period" ||
                leaf == "Clear Period Accounting";
        }

        public static int SasStatusCommand(string leaf)
        {
            if (leaf == "Protocol Accounting") return 20508;
            if (leaf == "Printer Test" || leaf == "Bill Validator Test") return 20502;
            return 0;
        }

        public static string SasStatusText(string leaf, int[] data)
        {
            if (data == null || data.Length == 0) return "—";
            if (SasStatusCommand(leaf) == 20508)
            {
                // SDK reads the first nine words. The RK3576 also sends a trailing word.
                if (data.Length < 9) return "Invalid reply";
                if (data[0] != 1 || data[1] != 1)
                    return "Link " + data[0] + " / valid " + data[1];
                return "Linked / valid";
            }
            if (SasStatusCommand(leaf) != 20502) return "—";
            if (data[0] != 0) return "Status " + data[0];
            if (leaf == "Printer Test" && data.Length >= 2)
                return "Printer status " + (data[1] & 255) + ((data[1] & 256) != 0 ? " (busy)" : "");
            if (leaf == "Bill Validator Test" && data.Length >= 3)
                return ((data[2] & 1) != 0 ? "Online" : "Offline") +
                    ((data[2] & 256) != 0 ? " (escrow)" : "") + " / code " + ((data[2] >> 16) & 255);
            return "—";
        }

        public static bool IsBackendLivePage(string leaf)
        {
            return leaf == "Game Master" || leaf == "Game Period" ||
                leaf == "Master Accounting" || leaf == "Period Accounting" ||
                leaf == "Hard Meter Setup" || leaf == "Version Information" ||
                leaf == "Game Diagnostics" || leaf == "Protocol Accounting" ||
                leaf == "Prize Master" || leaf == "Prize Period" ||
                leaf == "Door Button IO Diagnostics" || leaf == "Bill Accounting" || SasStatusCommand(leaf) != 0;
        }

        // A late reply is accepted only when its request is still pending and
        // the page that owns that poll is still active. Leaving a page clears
        // the pending flag and snapshot, so late packets are ignored.
        public static bool AcceptReply(bool requestPending, bool pageActive)
        {
            return requestPending && pageActive;
        }

        public static bool StoppedOnLeave(bool wasOnPage, bool onPage)
        {
            return wasOnPage && !onPage;
        }
    }
}
