using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace RouletteDeluxe
{
    public enum BallyBatchState { Loading, Ready, Failed, Cancelled }
    public enum BallyDependencyKind { ActiveQuery, Push, Session, Static, Local }
    public enum BallySubmitResult
    {
        Accepted, Refreshed, Duplicate, Published, UnknownDependency, Late,
        WrongEndpoint, Malformed, VersionConflict, Rejected
    }

    public sealed class BallyDependencyDefinition
    {
        public string Id;
        public int Command;
        public BallyDependencyKind Kind;
        public int ExpectedSource;
        public int ExpectedTarget;
        public int MinLength;
        public int MaxLength = int.MaxValue;
        public long LifetimeMs = long.MaxValue;
        public int VersionWord = -1;
        public string VersionGroup;
        // Non-empty groups are compared only after optional unit normalization.
        public string RedundancyGroup;
        public Func<int[], int[]> ComparisonProjection;
        // Returning false rejects the whole response as structurally invalid.
        public Predicate<int[]> Validate;
        internal BallyDependencyDefinition Freeze() { return (BallyDependencyDefinition)MemberwiseClone(); }
    }

    public sealed class BallyBatchReply
    {
        public string DependencyId;
        public int Command;
        public int Source;
        public int Target;
        public int[] Data;
        public long ReceivedMs;
        public long ReceiveSequence;
    }

    public sealed class BallyBatchEntry
    {
        public string DependencyId { get; private set; }
        public int Command { get; private set; }
        private readonly int[] data;
        // UI sees a read-only view; callers cannot mutate a published snapshot.
        public IReadOnlyList<int> Data { get { return new ReadOnlyCollection<int>(data); } }
        internal int[] RawData { get { return (int[])data.Clone(); } }
        public long ReceivedMs { get; private set; }
        public long ExpiresMs { get; private set; }
        public long ReceiveSequence { get; private set; }
        public bool BusinessValid { get; private set; }
        public string BusinessUnavailableReason { get; private set; }
        internal BallyBatchEntry(BallyBatchReply reply, long expires, bool valid, string reason)
        {
            DependencyId = reply.DependencyId;
            Command = reply.Command;
            data = (int[])reply.Data.Clone();
            ReceivedMs = reply.ReceivedMs;
            ExpiresMs = expires;
            ReceiveSequence = reply.ReceiveSequence;
            BusinessValid = valid;
            BusinessUnavailableReason = reason ?? "";
        }
    }

    public sealed class BallyBatchSnapshot
    {
        public string BatchId { get; private set; }
        public string ConnectionGeneration { get; private set; }
        public string PageInstance { get; private set; }
        public string PagePath { get; private set; }
        public long BatchNumber { get; private set; }
        public long StartedMs { get; private set; }
        public long PublishedMs { get; private set; }
        public long ValidUntilMs { get; private set; }
        public IList<BallyBatchEntry> Entries { get; private set; }
        internal BallyBatchSnapshot(string batchId, string connection, string pageInstance,
            string pagePath, long batchNumber, long startedMs, long publishedMs, long validUntil,
            IList<BallyBatchEntry> entries)
        {
            BatchId = batchId; ConnectionGeneration = connection; PageInstance = pageInstance;
            PagePath = pagePath; BatchNumber = batchNumber; StartedMs = startedMs;
            PublishedMs = publishedMs; ValidUntilMs = validUntil;
            Entries = new List<BallyBatchEntry>(entries).AsReadOnly();
        }
        public BallyBatchEntry Find(string dependencyId)
        {
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].DependencyId == dependencyId) return Entries[i];
            return null;
        }
    }

    // One frozen immutably-published batch. UI must read Snapshot only; partial slots are private.
    public sealed class BallyPageBatch
    {
        private readonly Dictionary<string, BallyDependencyDefinition> definitions =
            new Dictionary<string, BallyDependencyDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, BallyBatchEntry> received =
            new Dictionary<string, BallyBatchEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> versions = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> pending = new HashSet<string>(StringComparer.Ordinal);
        public string BatchId { get; private set; }
        public string ConnectionGeneration { get; private set; }
        public string PageInstance { get; private set; }
        public string PagePath { get; private set; }
        public long BatchNumber { get; private set; }
        public long StartedMs { get; private set; }
        public long DeadlineMs { get; private set; }
        public long RetryCount { get; private set; }
        public BallyBatchState State { get; private set; }
        public string FailureReason { get; private set; }
        public string ConflictDetail { get; private set; }
        public string ConflictExistingId { get; private set; }
        public int[] ConflictExistingData { get; private set; }
        public int[] ConflictIncomingData { get; private set; }
        public BallyBatchSnapshot Snapshot { get; private set; }
        public int PublishedCount { get; private set; }
        public int ReceivedCount { get { return received.Count; } }
        public IList<string> PendingIds
        {
            get { var list = new List<string>(pending); list.Sort(StringComparer.Ordinal); return list.AsReadOnly(); }
        }

        public BallyPageBatch(string connectionGeneration, string pageInstance, string pagePath,
            long batchNumber, long startedMs, long hardDeadlineMs, IEnumerable<BallyDependencyDefinition> dependencies)
        {
            if (string.IsNullOrEmpty(connectionGeneration) || string.IsNullOrEmpty(pageInstance) ||
                string.IsNullOrEmpty(pagePath) || batchNumber < 1 || hardDeadlineMs <= 0)
                throw new ArgumentException("Invalid batch identity or deadline");
            if (dependencies == null) throw new ArgumentNullException("dependencies");
            ConnectionGeneration = connectionGeneration; PageInstance = pageInstance; PagePath = pagePath;
            BatchNumber = batchNumber; StartedMs = startedMs; DeadlineMs = startedMs + hardDeadlineMs;
            BatchId = connectionGeneration + "/" + pageInstance + "/" + pagePath + "/" + batchNumber;
            ConflictDetail = ""; ConflictExistingId = "";
            foreach (var d in dependencies)
            {
                if (d == null || string.IsNullOrEmpty(d.Id) || definitions.ContainsKey(d.Id) ||
                    d.MinLength < 0 || d.MaxLength < d.MinLength || d.LifetimeMs <= 0)
                    throw new ArgumentException("Invalid or duplicate dependency definition");
                definitions.Add(d.Id, d.Freeze()); pending.Add(d.Id);
            }
            if (definitions.Count == 0) throw new ArgumentException("A batch needs dependencies");
            State = BallyBatchState.Loading; FailureReason = "";
        }

        public BallySubmitResult Submit(BallyBatchReply reply, long nowMs, out string detail)
        {
            detail = "";
            if (reply == null) { detail = "null reply"; return BallySubmitResult.Malformed; }
            if (State == BallyBatchState.Cancelled) { detail = "batch cancelled"; return BallySubmitResult.Late; }
            if (State == BallyBatchState.Failed) { detail = "batch already failed"; return BallySubmitResult.Late; }
            if (nowMs >= DeadlineMs && State == BallyBatchState.Loading)
            { Fail("timeout", nowMs); detail = "deadline passed"; return BallySubmitResult.Late; }
            if (State == BallyBatchState.Ready) { detail = "already published"; return BallySubmitResult.Duplicate; }
            BallyDependencyDefinition d;
            if (!definitions.TryGetValue(reply.DependencyId ?? "", out d))
            { detail = "unknown dependency"; return BallySubmitResult.UnknownDependency; }
            if (reply.Command != d.Command || reply.Source != d.ExpectedSource || reply.Target != d.ExpectedTarget)
            { detail = "wrong command or endpoint"; return BallySubmitResult.WrongEndpoint; }
            if (reply.Data == null || reply.Data.Length < d.MinLength || reply.Data.Length > d.MaxLength)
            { detail = "wrong payload length"; return BallySubmitResult.Malformed; }
            if (reply.ReceivedMs > nowMs || reply.ReceiveSequence <= 0)
            { detail = "reply outside this batch's receive order"; return BallySubmitResult.Malformed; }
            int[] copy = new int[reply.Data.Length]; Array.Copy(reply.Data, copy, copy.Length);
            if (d.Validate != null && !d.Validate(copy))
            { detail = "structural validation rejected"; return BallySubmitResult.Malformed; }
            if ((d.Kind == BallyDependencyKind.Push || d.Kind == BallyDependencyKind.ActiveQuery ||
                 d.Kind == BallyDependencyKind.Session) && reply.ReceivedMs < StartedMs)
            { detail = "dynamic evidence predates batch"; return BallySubmitResult.Late; }
            BallyBatchEntry prior;
            if (received.TryGetValue(d.Id, out prior))
            {
                if (nowMs < prior.ExpiresMs && Same(prior.Data, copy))
                {
                    if (d.Kind == BallyDependencyKind.Push)
                    {
                        long exp = Add(reply.ReceivedMs, d.LifetimeMs);
                        received[d.Id] = new BallyBatchEntry(reply, exp, prior.BusinessValid, prior.BusinessUnavailableReason);
                        return BallySubmitResult.Refreshed;
                    }
                    return BallySubmitResult.Duplicate;
                }
                if (nowMs < prior.ExpiresMs && d.Kind != BallyDependencyKind.Push)
                { detail = "conflicting duplicate"; Fail(detail, nowMs); return BallySubmitResult.Rejected; }
            }
            if (!string.IsNullOrEmpty(d.RedundancyGroup))
            {
                foreach (var pair in received)
                {
                    BallyDependencyDefinition otherDef;
                    if (!definitions.TryGetValue(pair.Key, out otherDef) ||
                        otherDef.RedundancyGroup != d.RedundancyGroup) continue;
                    int[] pNow = d.ComparisonProjection == null ? copy : d.ComparisonProjection(copy);
                    int[] pOld = otherDef.ComparisonProjection == null ? pair.Value.RawData :
                        otherDef.ComparisonProjection(pair.Value.RawData);
                    if (!Same(pNow ?? new int[0], pOld ?? new int[0]))
                    {
                        ConflictExistingId = pair.Key;
                        ConflictExistingData = (int[])pair.Value.RawData.Clone();
                        ConflictIncomingData = copy;
                        ConflictDetail = "source-conflict: " + pair.Key + " vs " + d.Id;
                        Fail("source-conflict", nowMs);
                        detail = ConflictDetail;
                        return BallySubmitResult.Rejected;
                    }
                }
            }
            if (d.VersionWord >= 0 && d.VersionWord < copy.Length)
            {
                string group = string.IsNullOrEmpty(d.VersionGroup) ? d.Id : d.VersionGroup;
                int existing;
                if (versions.TryGetValue(group, out existing) && existing != copy[d.VersionWord])
                {
                    ConflictExistingId = group;
                    ConflictExistingData = new[] { existing };
                    ConflictIncomingData = new[] { copy[d.VersionWord] };
                    ConflictDetail = "version-conflict: " + group;
                    detail = ConflictDetail;
                    Fail("version-conflict", nowMs);
                    return BallySubmitResult.VersionConflict;
                }
                versions[group] = copy[d.VersionWord];
            }
            string unavailable = BusinessUnavailable(d, copy);
            long life = d.LifetimeMs;
            if (d.Command == 20509 && unavailable.Length == 0 && copy.Length >= 4)
            {
                life = Math.Min(life, 4001L - copy[3]);
                if (nowMs >= Add(reply.ReceivedMs, life))
                {
                    unavailable = "meters-stale-age";
                    life = d.LifetimeMs;
                }
            }
            var entry = new BallyBatchEntry(reply, Add(reply.ReceivedMs, life), unavailable.Length == 0, unavailable);
            received[d.Id] = entry; pending.Remove(d.Id);
            if (pending.Count != 0) return BallySubmitResult.Accepted;
            Tick(nowMs);
            if (pending.Count != 0) return BallySubmitResult.Accepted;
            Publish(nowMs, "all-dependencies");
            return BallySubmitResult.Published;
        }

        public bool Tick(long nowMs)
        {
            if (State == BallyBatchState.Loading)
            {
                bool expiredAny = false;
                var expired = new List<string>();
                foreach (var pair in received) if (nowMs >= pair.Value.ExpiresMs) expired.Add(pair.Key);
                foreach (var id in expired) { received.Remove(id); pending.Add(id); expiredAny = true; }
                if (nowMs >= DeadlineMs) { Fail("timeout", nowMs); return true; }
                if (expiredAny) return true;
            }
            else if (State == BallyBatchState.Ready && nowMs >= Snapshot.ValidUntilMs)
            { Snapshot = null; State = BallyBatchState.Failed; FailureReason = "published snapshot expired"; return true; }
            return false;
        }

        public bool Cancel(long nowMs, string reason)
        {
            if (State == BallyBatchState.Cancelled || State == BallyBatchState.Failed) return false;
            Snapshot = null; State = BallyBatchState.Cancelled; FailureReason = reason ?? "cancelled";
            return true;
        }

        private void Fail(string reason, long nowMs)
        { if (State != BallyBatchState.Loading) return; State = BallyBatchState.Failed; FailureReason = reason; Snapshot = null; }
        private void Publish(long nowMs, string reason)
        {
            long valid = long.MaxValue;
            foreach (var e in received.Values) valid = Math.Min(valid, e.ExpiresMs);
            Snapshot = new BallyBatchSnapshot(BatchId, ConnectionGeneration, PageInstance, PagePath,
                BatchNumber, StartedMs, nowMs, valid, new List<BallyBatchEntry>(received.Values));
            State = BallyBatchState.Ready; FailureReason = ""; PublishedCount++;
        }

        // Firmware-valid error/invalid records are still replies; they never become business numbers.
        private static string BusinessUnavailable(BallyDependencyDefinition d, int[] data)
        {
            if (d.Command == 20509 && data.Length >= 4 && data[0] != 0)
                return data[0] == -2 ? "meters-invalid" : "status-nonzero";
            if (d.Command == 20509 && data.Length >= 4)
            {
                uint low = unchecked((uint)data[1]); uint high = unchecked((uint)data[2]);
                if (unchecked((uint)data[3]) > 4000) return "meters-stale-age";
                // 40 meters = low 32 bits + high 8 bits; high bit 8 is reserved/invalid.
                if ((high & ~0xFFU) != 0) return "meters-bad-mask";
                if (low == 0 && high == 0) return "meters-no-valid-slot";
            }
            if (d.Command == 20508 && data.Length >= 2 && (data[0] == 0 || data[1] == 0))
                return "protocol-not-linked-or-invalid";
            return "";
        }
        private static bool Same(IReadOnlyList<int> a, IReadOnlyList<int> b)
        { if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false; return true; }
        private static long Add(long a, long b)
        { if (b == long.MaxValue || a > long.MaxValue - b) return long.MaxValue; return a + b; }
    }
}
