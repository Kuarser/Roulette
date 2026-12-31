using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Hal;

namespace SBoxApi
{
public enum SBoxRoulettePhase
{
    Betting,
    Result,
    Double,
    FeatureOffer,
    FeatureActive,
    Settled
}

public sealed class SBoxRouletteState
{
    public int Status { get; private set; }
    public ulong RequestId { get; private set; }
    public ulong Revision { get; private set; }
    public SBoxRoulettePhase Phase { get; private set; }
    public static readonly int[] DenominationCents = {1,2,5,10,20,25,50,100,200,500,1000,2500,5000,10000,25000,50000};
    public bool CanSelectDenomination { get; private set; }
    public int DenominationIndex { get; private set; }
    public uint AvailableCredits { get { return DenominationIndex == 0 ? Credit : Credit / (uint)DenominationCents[DenominationIndex-1]; } }
    public int Profile { get; private set; }
    public uint Credit { get; private set; }
    public uint UnpaidWin { get; private set; }
    public int Pocket { get; private set; }
    public int Suit { get; private set; }
    public uint Rounds { get; private set; }
    public uint DoubleRounds { get; private set; }
    public uint Wager { get; private set; }
    public uint BaseReturn { get; private set; }
    public uint FinalReturn { get; private set; }
    public uint WinningRounds { get; private set; }
    public bool CanUndo { get; private set; }
    public int UndoSpot { get; private set; }
    public bool UndoRequestsBetState { get; private set; }
    public int UndoSounds { get; private set; }
    public int FeatureKind { get; private set; }
    public uint FeatureDraw { get; private set; }
    public bool FeaturePrepared { get; private set; }
    public int UndoSpace { get; private set; }
    public uint TotalBet { get; private set; }
    public bool DoubleSuitMode { get; private set; }
    public bool CanDouble { get; private set; }
    public bool DoubleMatched { get; private set; }
    public bool Ready { get; private set; }
    public int WinCategory { get; private set; }
    public IList<int> BetOrder { get; private set; }
    public IDictionary<int, uint> Bets { get; private set; }

    // The cabinet's stripped IL2CPP runtime lacks ReadOnlyDictionary<int,uint>.
    // Keep the decoded snapshot immutable without requiring new AOT metadata.
    private sealed class BetSnapshot : IDictionary<int, uint>
    {
        private readonly Dictionary<int, uint> values;
        public BetSnapshot(Dictionary<int, uint> source) { values = source; }
        public uint this[int key] { get => values[key]; set => throw new NotSupportedException(); }
        public ICollection<int> Keys => values.Keys;
        public ICollection<uint> Values => values.Values;
        public int Count => values.Count;
        public bool IsReadOnly => true;
        public bool TryGetValue(int key, out uint value) => values.TryGetValue(key, out value);
        public bool ContainsKey(int key) => values.ContainsKey(key);
        public bool Contains(KeyValuePair<int, uint> pair) =>
            values.TryGetValue(pair.Key, out uint value) && value == pair.Value;
        public void CopyTo(KeyValuePair<int, uint>[] array, int index) =>
            ((ICollection<KeyValuePair<int, uint>>)values).CopyTo(array, index);
        public IEnumerator<KeyValuePair<int, uint>> GetEnumerator() => values.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public void Add(int key, uint value) => throw new NotSupportedException();
        public void Add(KeyValuePair<int, uint> pair) => throw new NotSupportedException();
        public bool Remove(int key) => throw new NotSupportedException();
        public bool Remove(KeyValuePair<int, uint> pair) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
    }

    internal static ulong Join(int low, int high)
    {
        return unchecked((uint)low) | ((ulong)unchecked((uint)high) << 32);
    }

    public static bool TryDecode(int[] words, out SBoxRouletteState state)
    {
        state = null;
        if (words == null || words.Length < 32 || words[0] != SBoxRouletteSession.Magic ||
            words[1] != 2 || ((uint)words[21] >> 24) > DenominationCents.Length || words[26] < 0 || words[26] > 157 ||
            words.Length != 32 + words[26] * 2 || words[7] < 0 || words[7] > 5 ||
            (words[30] != 0 && words[30] != 1))
            return false;
        if (words[30] == 1 &&
            ((words[8] != 89 && words[8] != 93 && words[8] != 97) || words[11] < -1 ||
             words[11] > 36 || words[12] < -1 || words[12] > 3 || words[25] < 0 ||
             words[25] > 384 || words[14] < 0 || words[14] > 16))
            return false;
        var bets = new Dictionary<int, uint>();
        var order = new List<int>();
        ulong total = 0;
        for (int i = 32; i < words.Length; i += 2)
        {
            int id = words[i];
            uint amount = unchecked((uint)words[i + 1]);
            if (id < 100 || id > 256 || amount < 1 || amount > 99 || bets.ContainsKey(id))
                return false;
            bets.Add(id, amount);
            order.Add(id);
            total += amount;
        }
        if (total != unchecked((uint)words[27]))
            return false;
        state = new SBoxRouletteState {
            Status = words[2],
            RequestId = Join(words[3], words[4]),
            Revision = Join(words[5], words[6]),
            Phase = (SBoxRoulettePhase)words[7],
            Profile = words[8],
            DenominationIndex = (int)((uint)words[21] >> 24),
            CanSelectDenomination = (words[21] & (1 << 22)) != 0,
            Credit = unchecked((uint)words[9]),
            UnpaidWin = unchecked((uint)words[10]),
            Pocket = words[11],
            Suit = words[12],
            Rounds = unchecked((uint)words[13]),
            DoubleRounds = unchecked((uint)words[14]),
            Wager = unchecked((uint)words[15]),
            BaseReturn = unchecked((uint)words[16]),
            FinalReturn = unchecked((uint)words[17]),
            WinningRounds = unchecked((uint)words[18]),
            CanUndo = words[19] != 0,
            UndoSpot = words[20],
            UndoSounds = words[21] & 0xffff,
            UndoRequestsBetState = (words[21] & 0x10000) != 0,
            FeatureKind = words[22],
            FeatureDraw = unchecked((uint)words[23]),
            FeaturePrepared = words[24] != 0,
            UndoSpace = words[25],
            TotalBet = unchecked((uint)words[27]),
            CanDouble = (words[28] & 1) != 0,
            DoubleSuitMode = (words[28] & 2) != 0,
            DoubleMatched = words[29] != 0,
            Ready = words[30] == 1,
            WinCategory = words[31],
            BetOrder = order.AsReadOnly(),
            Bets = new BetSnapshot(bets)
        };
        return true;
    }
}

/// <summary>Store is bound to one physical board. Save must finish before returning.
/// A null request is a durable completed tombstone, not an unverified deletion.</summary>
public interface ISBoxRouletteRequestStore
{
    SBoxPacket Load();
    void Save(SBoxPacket request);
}

public sealed class SBoxRouletteFileStore : ISBoxRouletteRequestStore
{
    private readonly string path;
    private ulong generation;
    private bool loaded;
    public SBoxRouletteFileStore(string absolutePath)
    {
        if (String.IsNullOrEmpty(absolutePath) || !Path.IsPathRooted(absolutePath))
            throw new ArgumentException(
                "Use a persistentDataPath location dedicated to this board.");
        path = absolutePath;
    }
    private static bool ReadRecord(string file, out ulong version, out SBoxPacket packet)
    {
        version = 0;
        packet = null;
        if (!File.Exists(file))
            return false;
        byte[] data = File.ReadAllBytes(file);
        if (data.Length < 48 || data.Length > 144)
            return false;
        int size = data.Length - 32;
        using (SHA256 hash = SHA256.Create())
        {
            byte[] digest = hash.ComputeHash(data, 0, size);
            for (int i = 0; i < 32; i++)
                if (data[size + i] != digest[i])
                    return false;
        }
        using (var reader = new BinaryReader(new MemoryStream(data, 0, size)))
        {
            version = reader.ReadUInt64();
            int command = reader.ReadInt32(), count = reader.ReadInt32();
            if (version == 0)
                return false;
            if (command == 0 && count == 0 && size == 16)
                return true;
            if (command < 20101 || command > 20104 || count < 9 || count > 24 ||
                size != 16 + count * 4)
                return false;
            packet = new SBoxPacket(command, 1, 2, count);
            for (int i = 0; i < count; i++)
                packet.data[i] = reader.ReadInt32();
            return packet.data[0] == SBoxRouletteSession.Magic && (packet.data[1] & 255) == 2 && ((uint)packet.data[1] >> 8) <= SBoxRouletteState.DenominationCents.Length &&
                   packet.data[7] == count - 9 &&
                   SBoxRouletteState.Join(packet.data[2], packet.data[3]) != 0;
        }
    }
    public SBoxPacket Load()
    {
        ulong firstVersion, secondVersion;
        SBoxPacket first, second;
        bool a = ReadRecord(path + ".0", out firstVersion, out first);
        bool b = ReadRecord(path + ".1", out secondVersion, out second);
        if (!a && !b && (File.Exists(path + ".0") || File.Exists(path + ".1")))
            throw new IOException("No valid roulette request record; play remains blocked.");
        if (a && b && firstVersion == secondVersion)
            throw new IOException("Conflicting roulette request generations.");
        loaded = true;
        generation = a && (!b || firstVersion > secondVersion) ? firstVersion
                     : b                                       ? secondVersion
                                                               : 0;
        return a && (!b || firstVersion > secondVersion) ? first : b ? second : null;
    }
    public void Save(SBoxPacket packet)
    {
        if (!loaded)
            Load();
        if (generation == UInt64.MaxValue)
            throw new IOException("Request store generation exhausted.");
        ulong next = generation + 1;
        byte[] body;
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(next);
                writer.Write(packet == null ? 0 : packet.cmd);
                writer.Write(packet == null ? 0 : packet.data.Length);
                if (packet != null)
                    foreach (int word in packet.data)
                        writer.Write(word);
                writer.Flush();
                body = stream.ToArray();
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string target = path + "." + (next & 1);
        using (var file = new FileStream(target, FileMode.Create, FileAccess.Write,
                                         FileShare.None)) using (SHA256 hash = SHA256.Create())
        {
            file.Write(body, 0, body.Length);
            byte[] digest = hash.ComputeHash(body);
            file.Write(digest, 0, digest.Length);
            file.Flush(true);
        }
        ulong verified;
        SBoxPacket saved;
        if (!ReadRecord(target, out verified, out saved) || verified != next)
            throw new IOException("Pending roulette request did not verify.");
        generation = next;
    }
}

/// <summary>One board, one in-flight durable request, callbacks on the SBox event thread.
/// No local RNG or local balance mutation. Call Tick from the Unity main loop.</summary>
public sealed class SBoxRouletteSession : IDisposable
{
    public const int Magic = 0x52444c31;
    private static SBoxRouletteSession owner;
    private readonly ISBoxRouletteRequestStore store;
    private readonly List<int> listeners = new List<int>();
    private SBoxPacket pending;
    private ulong queryId;
    private float elapsed;
    private bool disposed;
    public SBoxRouletteState State { get; private set; }
    public bool Busy
    {
        get {
            return pending != null;
        }
    }
    public bool CanSend
    {
        get {
            return !disposed && !Busy && State != null && State.Ready;
        }
    }
    public event Action<int[]> SnapshotAccepted;
    public event Action<SBoxRouletteState> StateChanged;
    public event Action<int, SBoxRouletteState> Completed;
    public event Action<string> Failure;

    public SBoxRouletteSession(ISBoxRouletteRequestStore durableStore)
    {
        if (durableStore == null)
            throw new ArgumentNullException("durableStore");
        if (owner != null)
            throw new InvalidOperationException("A roulette session already owns this transport.");
        store = durableStore;
        pending = store.Load();
        owner = this;
        try
        {
            for (int cmd = 20101; cmd <= 20105; cmd++)
            {
                if (!SBoxIOEvent.TryAddListener(cmd, OnPacket))
                    throw new InvalidOperationException("SBox command is already owned: " + cmd);
                listeners.Add(cmd);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }
    public bool Refresh()
    {
        if (disposed)
            throw new ObjectDisposedException("SBoxRouletteSession");
        queryId++;
        if (queryId == 0)
            queryId = 1;
        elapsed = 0;
        return Write(new SBoxPacket(20105, 1, 2, 4) {
            data = new[] { Magic, 2, unchecked((int)queryId), unchecked((int)(queryId >> 32)) }
        });
    }
    public void Tick(float seconds)
    {
        if (disposed || seconds < 0 || Single.IsNaN(seconds) || Single.IsInfinity(seconds))
            return;
        elapsed += seconds;
        if (elapsed >= 2f)
            Refresh();
    }
    private bool Write(SBoxPacket packet)
    {
        try
        {
            // Transport may retain or mutate its buffer; the durable request stays private.
            var copy = new SBoxPacket(packet.cmd, 1, 2,
                                      packet.data.Length) { data = (int[])packet.data.Clone() };
            if (SBoxIOStream.Write(copy))
                return true;
            Report("SBox write failed; the pending request is retained for recovery.");
        }
        catch (Exception error)
        {
            Report("SBox transport: " + error.Message);
        }
        return false;
    }
    private void Report(string message)
    {
        var callback = Failure;
        if (callback != null)
            callback(message);
    }
    private bool Send(int command, int operation, params int[] payload)
    {
        if (!CanSend)
            return false;
        if (State.Revision == UInt64.MaxValue)
        {
            Report("Roulette sequence exhausted.");
            return false;
        }
        ulong id = State.Revision + 1;
        int[] data = new int[9 + payload.Length];
        data[0] = Magic;
        data[1] = 2 | (State.DenominationIndex << 8);
        data[2] = unchecked((int)id);
        data[3] = unchecked((int)(id >> 32));
        data[4] = unchecked((int)State.Revision);
        data[5] = unchecked((int)(State.Revision >> 32));
        data[6] = operation;
        data[7] = payload.Length;
        data[8] = unchecked((int)State.Credit);
        Array.Copy(payload, 0, data, 9, payload.Length);
        var packet = new SBoxPacket(command, 1, 2, data.Length) { data = data };
        try
        {
            store.Save(packet);
        }
        catch (Exception error)
        {
            Report("Pending request could not be saved: " + error.Message);
            return false;
        }
        pending = packet;
        elapsed = 0;
        Write(pending);
        return true; // Accepted durably, including an uncertain transport write.
    }
    private void OnPacket(SBoxPacket packet)
    {
        SBoxRouletteState state;
        if (disposed || packet == null || packet.source != 2 || packet.target != 1 ||
            !SBoxRouletteState.TryDecode(packet.data, out state))
            return;
        if (packet.cmd == 20105)
        {
            if (state.RequestId != queryId)
                return;
            if (pending != null)
            {
                ulong id = SBoxRouletteState.Join(pending.data[2], pending.data[3]);
                ulong expected = SBoxRouletteState.Join(pending.data[4], pending.data[5]);
                if (!state.Ready || (state.Revision != id && state.Revision != expected))
                {
                    Report(
                        "Board state cannot reconcile the pending request; play remains blocked.");
                    return;
                }
                // Always request the exact receipt, even if the query proves a revision was
                // committed.
                elapsed = 0;
                Write(pending);
                return;
            }
            if (State != null && state.Revision < State.Revision)
                return;
            State = state;
            var accepted = SnapshotAccepted;
            if (accepted != null) accepted((int[])packet.data.Clone());
            var changed = StateChanged;
            if (changed != null)
                changed(state);
            return;
        }
        if (pending == null || packet.cmd != pending.cmd ||
            state.RequestId != SBoxRouletteState.Join(pending.data[2], pending.data[3]))
            return;
        if (state.Status == -13 || state.Status == -10 || state.Status == -11)
        {
            Report("Roulette request is unresolved, status " + state.Status +
                   "; pending data retained.");
            return;
        }
        if (!state.Ready || (state.Status == 0 && state.Revision != state.RequestId) ||
            (state.Status != 0 &&
             state.Revision != SBoxRouletteState.Join(pending.data[4], pending.data[5])))
            return;
        try
        {
            store.Save(null);
        }
        catch (Exception error)
        {
            Report("Receipt could not be saved: " + error.Message);
            return;
        }
        int command = pending.cmd;
        pending = null;
        State = state;
        var update = StateChanged;
        if (update != null)
            update(state);
        var done = Completed;
        if (done != null)
            done(command, state);
        if (state.Status != 0)
            Report("Board rejected roulette request: " + state.Status);
    }
    public bool SelectDenomination(int index)
    {
        return CanSend && State.CanSelectDenomination && index > 0 &&
            index <= SBoxRouletteState.DenominationCents.Length && Send(20101, 17, index);
    }
    public bool SetProfile(int profile)
    {
        return Send(20101, 0, profile);
    }
    public bool PlaceBet(int betId, uint credits)
    {
        return Send(20101, 1, betId, unchecked((int)credits));
    }
    public bool Neighbors(int pocket, uint credits)
    {
        return Send(20101, 2, pocket, unchecked((int)credits));
    }
    public bool Sector(int sector, uint credits)
    {
        return Send(20101, 3, sector, unchecked((int)credits));
    }
    public bool Undo()
    {
        return Send(20101, 4);
    }
    public bool Clear()
    {
        return Send(20101, 5);
    }
    public bool Repeat()
    {
        return Send(20101, 6);
    }
    public bool NextRound()
    {
        return Send(20101, 7);
    }
    public bool Spin()
    {
        return Send(20102, 8);
    }
    public bool StartDouble(bool suitMode = false)
    {
        return Send(20103, 9, suitMode ? 1 : 0);
    }
    public bool GuessDouble(int choice)
    {
        return Send(20103, 10, choice);
    }
    public bool Collect()
    {
        return Send(20102, 11);
    }
    public bool RequestResidualCredit(long balance, long target, int originalOption)
    {
        return Send(20104, 12, unchecked((int)balance), unchecked((int)(balance >> 32)),
                    unchecked((int)target), unchecked((int)(target >> 32)), originalOption);
    }
    public bool AcceptFeature()
    {
        return Send(20104, 13);
    }
    public bool CancelFeature()
    {
        return Send(20104, 14);
    }
    public bool NotifyFeatureEvent(int eventId)
    {
        return Send(20104, 15, eventId);
    }
    public bool CompleteFeature()
    {
        return Send(20104, 16);
    }
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        foreach (int command in listeners)
            SBoxIOEvent.RemoveListener(command, OnPacket);
        listeners.Clear();
        if (owner == this)
            owner = null;
        // No pending request is deleted on teardown.
    }
}
}
