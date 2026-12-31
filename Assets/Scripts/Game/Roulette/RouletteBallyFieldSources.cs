using System;
using System.Collections.Generic;

namespace RouletteDeluxe
{
    public sealed class BallyPlayerAccount
    {
        public int PlayerId;
        public long CoinIn, CoinOut, ScoreIn, ScoreOut, Credit, Bets, Wins;
        public long NetRetention { get { return Bets - Wins; } }
    }

    public sealed class BallyGameAccountDecoded
    {
        public bool StructuralValid;
        public int Result;
        public string Error = "";
        public IList<BallyPlayerAccount> Players;
        public bool HasDuplicatePlayerIds;
        public bool HasNonContiguousOrOutOfOrderIds;
        public long TotalCoinIn, TotalCoinOut, TotalScoreIn, TotalScoreOut;
        public long TotalCredit, TotalBets, TotalWins;
        public long TotalNetRetention { get { return TotalBets - TotalWins; } }
        public double? HoldPercent(long bets, long wins)
        { return bets > 0 ? (double)(bets - wins) * 100.0 / bets : (double?)null; }
        public double? YieldPercent(long bets, long wins)
        { return bets > 0 ? (double)wins * 100.0 / bets : (double?)null; }
    }

    public sealed class BallyMeterSlot
    {
        public int Index;
        public bool Valid;
        public ulong Value;
    }

    public sealed class BallyMetersDecoded
    {
        public int StructuralError;
        public string Error = "";
        public int Status;
        public uint ValidMaskLow, ValidMaskHigh, MaxAgeMs;
        public bool BusinessValid;
        public IList<BallyMeterSlot> Slots;
        public bool IsSlotValid(int index)
        { return index >= 0 && index < 40 && (index < 32 ? (ValidMaskLow & (1U << index)) != 0 : (ValidMaskHigh & (1U << (index - 32))) != 0); }
        public ulong? Value(int index) { return BusinessValid && IsSlotValid(index) ? (ulong?)Slots[index].Value : null; }
    }

    public sealed class BallyProtocolDecoded
    {
        public bool StructuralValid;
        public bool BusinessValid;
        public string Error = "";
        public int Linked, StatusValid, PlayEnabled, SoundEnabled, AftLockState, HandpayPending, CashoutState, CashoutError, FeatureFlags;
        public int? Word10;
        public int[] Raw;
    }

    // Shared decoders used by both menu display and independent tests; no UI or transport here.
    public static class BallyCardFieldSources
    {
        public static BallyGameAccountDecoded DecodeGameAccount(int[] words)
        {
            var r = new BallyGameAccountDecoded { Players = new List<BallyPlayerAccount>().AsReadOnly() };
            if (words == null || words.Length != 65)
            { r.Error = "20016 requires confirmed 65-word format"; return r; }
            r.Result = words[0];
            if (words[0] != 0) { r.Error = "20016 result nonzero"; return r; }
            var players = new List<BallyPlayerAccount>();
            var ids = new HashSet<int>();
            for (int pos = 1; pos <= 57; pos += 8)
            {
                var p = new BallyPlayerAccount {
                    PlayerId = words[pos], CoinIn = unchecked((uint)words[pos + 1]),
                    CoinOut = unchecked((uint)words[pos + 2]), ScoreIn = unchecked((uint)words[pos + 3]),
                    ScoreOut = unchecked((uint)words[pos + 4]), Credit = unchecked((uint)words[pos + 5]),
                    Bets = unchecked((uint)words[pos + 6]), Wins = unchecked((uint)words[pos + 7])
                };
                if (p.PlayerId < 0) { r.Error = "negative player id"; return r; }
                if (!ids.Add(p.PlayerId)) r.HasDuplicatePlayerIds = true;
                if (p.PlayerId != players.Count) r.HasNonContiguousOrOutOfOrderIds = true;
                players.Add(p);
                r.TotalCoinIn += p.CoinIn; r.TotalCoinOut += p.CoinOut;
                r.TotalScoreIn += p.ScoreIn; r.TotalScoreOut += p.ScoreOut;
                r.TotalCredit += p.Credit; r.TotalBets += p.Bets; r.TotalWins += p.Wins;
            }
            r.Players = players.AsReadOnly(); r.StructuralValid = true;
            return r;
        }

        public static BallyMetersDecoded DecodeMeters(int[] words)
        {
            var r = new BallyMetersDecoded { Slots = new List<BallyMeterSlot>(40).AsReadOnly() };
            if (words == null || words.Length != 84)
            { r.StructuralError = -1; r.Error = "20509 requires exactly 84 words"; return r; }
            r.Status = words[0];
            r.ValidMaskLow = unchecked((uint)words[1]);
            r.ValidMaskHigh = unchecked((uint)words[2]);
            r.MaxAgeMs = unchecked((uint)words[3]);
            var slots = new List<BallyMeterSlot>(40);
            int validCount = 0;
            for (int i = 0; i < 40; i++)
            {
                ulong low = unchecked((uint)words[4 + i * 2]);
                ulong high = unchecked((uint)words[5 + i * 2]);
                ulong value = low | (high << 32);
                bool valid = r.IsSlotValid(i);
                if (valid) validCount++;
                slots.Add(new BallyMeterSlot { Index = i, Valid = valid, Value = valid ? value : 0 });
            }
            r.Slots = slots.AsReadOnly();
            if (r.Status != 0) r.Error = "NonZeroStatus";
            else if ((r.ValidMaskHigh & ~0xFFU) != 0) r.Error = "BadMask";
            else if (r.MaxAgeMs > 4000) r.Error = "StaleAge";
            else if (validCount == 0) r.Error = "NoValidSlots";
            else { r.BusinessValid = true; r.Error = ""; }
            return r;
        }

        public static BallyProtocolDecoded DecodeProtocol20508(int[] words)
        {
            var r = new BallyProtocolDecoded { Raw = words == null ? new int[0] : (int[])words.Clone() };
            if (words == null || words.Length < 9 || words.Length > 10)
            { r.Error = "20508 requires 9 or 10 words"; return r; }
            r.StructuralValid = true;
            r.Linked = words[0]; r.StatusValid = words[1]; r.PlayEnabled = words[2];
            r.SoundEnabled = words[3]; r.AftLockState = words[4]; r.HandpayPending = words[5];
            r.CashoutState = words[6]; r.CashoutError = words[7]; r.FeatureFlags = words[8];
            if (words.Length >= 10) r.Word10 = words[9];
            if (r.Linked == 0 || r.StatusValid == 0) { r.Error = "NotLinkedOrStatusInvalid"; return r; }
            r.BusinessValid = true;
            return r;
        }
    }
}
