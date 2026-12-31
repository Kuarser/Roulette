using System;
using System.Text;

namespace RouletteDeluxe
{
    // Sources that can contribute a period baseline to Clear Period. The set of
    // required sources is decided by configuration, never by temporary availability.
    [Flags]
    internal enum BallyClearPeriodSource
    {
        None = 0,
        Session = 1,
        Meter20509 = 2,
        Account20016 = 4,
        Board = 8
    }

    internal enum BallyClearPeriodPhase
    {
        Idle,
        Draining,
        Isolating,
        AwaitingReplies,
        Holding,
        Succeeded,
        Failed,
        Cancelled
    }

    internal sealed class BallyClearPeriodSnapshot
    {
        public BallyClearPeriodSource required;
        public bool meterPresent;
        public int[] meterData;
        public float meterReceivedAt;
        public bool accountPresent;
        public int[] accountData;
        public float accountReceivedAt;
    }

    internal static class BallyClearPeriodRules
    {
        public const int MeterCommand = 20509;
        public const int AccountCommand = 20016;
        public const int MeterReplyLength = 84;
        public const int AccountReplyLength = 65;

        public static string DescribeSources(BallyClearPeriodSource sources)
        {
            StringBuilder text = new StringBuilder();
            AppendSource(text, sources, BallyClearPeriodSource.Session, "local session ledger");
            AppendSource(text, sources, BallyClearPeriodSource.Meter20509, "20509 meter snapshot");
            AppendSource(text, sources, BallyClearPeriodSource.Account20016, "20016 card account snapshot");
            AppendSource(text, sources, BallyClearPeriodSource.Board, "board state snapshot");
            return text.Length == 0 ? "none" : text.ToString();
        }

        private static void AppendSource(StringBuilder text, BallyClearPeriodSource sources,
            BallyClearPeriodSource flag, string label)
        {
            if ((sources & flag) == 0) return;
            if (text.Length > 0) text.Append("; ");
            text.Append(label);
        }

        // Protocol replies carry no per-request id. Validation is therefore strict:
        // exact command/source/target/length, result code 0 and every one of the 40
        // meter slots valid. A partial response can never become a partial baseline.
        public static bool TryValidateMeterReply(int source, int target, int[] data, out string error)
        {
            error = null;
            if (source != 2 || target != 1)
            {
                error = "20509 source/target mismatch (source=" + source + ", target=" + target + ")";
                return false;
            }
            if (data == null || data.Length != MeterReplyLength)
            {
                error = "20509 length=" + (data == null ? 0 : data.Length) + " expected=" + MeterReplyLength;
                return false;
            }
            if (data[0] != 0)
            {
                error = "20509 status=" + data[0];
                return false;
            }
            BallyCardMeterSnapshot frame;
            if (BallyCardSnapshotRules.ParseMeterFrame(data, out frame) != BallyMeterFrameState.Ok)
            {
                error = frame.Error;
                return false;
            }
            if (frame.ValidCount != BallyCardSnapshotRules.MeterCount)
            {
                error = "20509 valid mask incomplete";
                return false;
            }
            return true;
        }

        public static bool TryValidateAccountReply(int source, int target, int[] data, out string error)
        {
            error = null;
            if (source != 2 || target != 1)
            {
                error = "20016 source/target mismatch (source=" + source + ", target=" + target + ")";
                return false;
            }
            if (data == null || data.Length != AccountReplyLength)
            {
                error = "20016 length=" + (data == null ? 0 : data.Length) + " expected=" + AccountReplyLength;
                return false;
            }
            if (data[0] != 0)
            {
                error = "20016 result=" + data[0];
                return false;
            }
            return true;
        }

        public static bool TryParseMeterValues(int[] data, out ulong[] values)
        {
            values = null;
            string error;
            if (!TryValidateMeterReply(2, 1, data, out error)) return false;
            values = new ulong[40];
            for (int i = 0; i < values.Length; ++i)
                values[i] = unchecked((uint)data[4 + 2 * i]) |
                    ((ulong)unchecked((uint)data[5 + 2 * i]) << 32);
            return true;
        }

        // Returns raw 64-bit totals in the stable field order coinIn, coinOut,
        // scoreIn, scoreOut, bets, wins. Each player holds unsigned 32-bit values;
        // summing eight players fits in unsigned 64 bits without sign overflow.
        public static bool TryParseAccountTotals(int[] data, out ulong[] totals)
        {
            totals = null;
            string error;
            if (!TryValidateAccountReply(2, 1, data, out error)) return false;
            ulong[] order = new ulong[6];
            for (int p = 0; p < 8; ++p)
            {
                int b = 1 + p * 8;
                order[0] += unchecked((uint)data[b + 1]);
                order[1] += unchecked((uint)data[b + 2]);
                order[2] += unchecked((uint)data[b + 3]);
                order[3] += unchecked((uint)data[b + 4]);
                order[4] += unchecked((uint)data[b + 6]);
                order[5] += unchecked((uint)data[b + 7]);
            }
            totals = order;
            return true;
        }
    }

    // One Clear Period attempt. It isolates the read channel from the pollers,
    // sends exactly one read per required device source, validates replies and
    // commits only after a quiet hold window with fresh data. Without protocol
    // request ids, any extra/unsolicited reply makes attribution ambiguous and
    // aborts the attempt without committing.
    internal sealed class BallyClearPeriodController
    {
        private sealed class ReplyChannel
        {
            public int command;
            public bool required;
            public bool legacyPending;
            public float legacySentAt;
            public float legacyDeadline;
            public bool waitingLegacy;
            public bool sent;
            public float sentAt;
            public bool replyReceived;
            public int[] replyData;
            public float receivedAt;
            public float maxAge;
        }

        private readonly Func<int, bool> sendRequest;
        private readonly Func<BallyClearPeriodSnapshot, string> commitSnapshot;
        private readonly float timeoutSeconds;
        private readonly float isolationSeconds;
        private readonly float holdSeconds;
        private readonly float oldRequestMaxAge;
        private readonly float meterMaxAge;
        private readonly float accountMaxAge;
        private readonly ReplyChannel meter;
        private readonly ReplyChannel account;

        private float startedAt;
        private float deadline;
        private float isolationUntil;
        private float holdUntil;

        public BallyClearPeriodPhase Phase { get; private set; }
        public string Message { get; private set; }
        public BallyClearPeriodSnapshot Snapshot { get; private set; }
        public BallyClearPeriodSource RequiredSources { get; private set; }
        public int CommitCalls { get; private set; }
        public int SendCalls { get; private set; }

        public BallyClearPeriodController(Func<int, bool> sendRequest,
            Func<BallyClearPeriodSnapshot, string> commitSnapshot,
            float timeoutSeconds = 5f, float isolationSeconds = 0.25f,
            float holdSeconds = 0.2f, float oldRequestMaxAge = 3.5f,
            float meterMaxAge = 4f, float accountMaxAge = 3f)
        {
            this.sendRequest = sendRequest;
            this.commitSnapshot = commitSnapshot;
            this.timeoutSeconds = timeoutSeconds;
            this.isolationSeconds = isolationSeconds;
            this.holdSeconds = holdSeconds;
            this.oldRequestMaxAge = oldRequestMaxAge;
            this.meterMaxAge = meterMaxAge;
            this.accountMaxAge = accountMaxAge;
            Phase = BallyClearPeriodPhase.Idle;
            Message = "";
            meter = new ReplyChannel { command = BallyClearPeriodRules.MeterCommand, maxAge = meterMaxAge };
            account = new ReplyChannel { command = BallyClearPeriodRules.AccountCommand, maxAge = accountMaxAge };
        }

        public bool IsActive
        {
            get
            {
                return Phase == BallyClearPeriodPhase.Draining ||
                    Phase == BallyClearPeriodPhase.Isolating ||
                    Phase == BallyClearPeriodPhase.AwaitingReplies ||
                    Phase == BallyClearPeriodPhase.Holding;
            }
        }

        public void Reset()
        {
            if (IsActive) return;
            Phase = BallyClearPeriodPhase.Idle;
            Message = "";
            Snapshot = null;
            RequiredSources = BallyClearPeriodSource.None;
        }

        public bool Begin(BallyClearPeriodSource requiredSources, float now,
            bool legacyMeterPending, float legacyMeterSentAt,
            bool legacyAccountPending, float legacyAccountSentAt)
        {
            if (IsActive)
            {
                Message = "Clear Period already in progress";
                return false;
            }
            if (Phase == BallyClearPeriodPhase.Succeeded)
            {
                Message = "Clear Period already completed";
                return false;
            }
            if (requiredSources == BallyClearPeriodSource.None)
            {
                Phase = BallyClearPeriodPhase.Failed;
                Message = "Clear Period scope is empty";
                return false;
            }

            RequiredSources = requiredSources;
            Snapshot = new BallyClearPeriodSnapshot { required = requiredSources };
            CommitCalls = 0;
            SendCalls = 0;
            startedAt = now;
            deadline = now + timeoutSeconds;
            holdUntil = 0f;
            isolationUntil = 0f;

            meter.required = (requiredSources & BallyClearPeriodSource.Meter20509) != 0;
            account.required = (requiredSources & BallyClearPeriodSource.Account20016) != 0;
            ConfigureLegacy(meter, legacyMeterPending, legacyMeterSentAt, now);
            ConfigureLegacy(account, legacyAccountPending, legacyAccountSentAt, now);

            if ((meter.legacyPending && now > meter.legacyDeadline) ||
                (account.legacyPending && now > account.legacyDeadline))
            {
                Fail((meter.legacyPending && now > meter.legacyDeadline ? "20509" : "20016") +
                    " previous request is still pending; cannot isolate the read channel");
                return true;
            }

            if (meter.waitingLegacy || account.waitingLegacy)
            {
                Phase = BallyClearPeriodPhase.Draining;
                Message = "Waiting for existing in-flight requests to finish";
            }
            else
            {
                Phase = BallyClearPeriodPhase.Isolating;
                isolationUntil = now + isolationSeconds;
                Message = "Isolating read channel before sending Clear Period queries";
            }
            return true;
        }

        private void ConfigureLegacy(ReplyChannel channel, bool pending, float sentAt, float now)
        {
            channel.legacyPending = pending;
            channel.legacySentAt = sentAt;
            channel.waitingLegacy = pending;
            channel.legacyDeadline = pending ? sentAt + oldRequestMaxAge : 0f;
            channel.sent = false;
            channel.sentAt = 0f;
            channel.replyReceived = false;
            channel.replyData = null;
            channel.receivedAt = 0f;
        }

        public void Tick(float now)
        {
            if (!IsActive) return;

            if (now > deadline)
            {
                Fail("Clear Period timed out; no baseline or PeriodBill change was committed");
                return;
            }

            if (Phase == BallyClearPeriodPhase.Draining)
            {
                ReplyChannel[] channels = { meter, account };
                for (int i = 0; i < channels.Length; ++i)
                {
                    ReplyChannel channel = channels[i];
                    if (channel.waitingLegacy && now > channel.legacyDeadline)
                    {
                        Fail(channel.command + " previous request did not finish; cannot isolate the read channel");
                        return;
                    }
                }
                if (!meter.waitingLegacy && !account.waitingLegacy)
                {
                    Phase = BallyClearPeriodPhase.Isolating;
                    isolationUntil = now + isolationSeconds;
                    Message = "Isolating read channel before sending Clear Period queries";
                }
            }

            if (Phase == BallyClearPeriodPhase.Isolating && now >= isolationUntil)
            {
                SendRequests(now);
                if (Phase != BallyClearPeriodPhase.AwaitingReplies && Phase != BallyClearPeriodPhase.Holding)
                    return;
            }

            if (Phase == BallyClearPeriodPhase.AwaitingReplies)
            {
                if (RequiredDeviceRepliesComplete())
                {
                    holdUntil = now + holdSeconds;
                    Phase = BallyClearPeriodPhase.Holding;
                    Message = "Replies received; holding before commit";
                }
                else return;
            }

            if (Phase == BallyClearPeriodPhase.Holding && now >= holdUntil)
            {
                if (!RequiredDeviceRepliesComplete())
                {
                    Fail("required device snapshot is incomplete");
                    return;
                }
                if (!ValidateFreshness(now, out string ageError))
                {
                    Fail(ageError);
                    return;
                }
                CommitCalls++;
                string error = null;
                try
                {
                    error = commitSnapshot == null ? "commit callback is unavailable" : commitSnapshot(Snapshot);
                }
                catch (Exception e)
                {
                    error = "commit exception: " + e.GetType().Name + ": " + e.Message;
                }
                if (!string.IsNullOrEmpty(error))
                {
                    Fail(error);
                    return;
                }
                Phase = BallyClearPeriodPhase.Succeeded;
                Message = "Clear Period complete; required snapshots and PeriodBill were committed atomically";
            }
        }

        private void SendRequests(float now)
        {
            ReplyChannel[] channels = { meter, account };
            for (int i = 0; i < channels.Length; ++i)
            {
                ReplyChannel channel = channels[i];
                channel.sent = channel.required;
                channel.sentAt = channel.required ? now : 0f;
            }

            for (int i = 0; i < channels.Length; ++i)
            {
                ReplyChannel channel = channels[i];
                if (!channel.required) continue;
                bool written;
                try
                {
                    SendCalls++;
                    written = sendRequest != null && sendRequest(channel.command);
                }
                catch (Exception e)
                {
                    Fail(channel.command + " read request failed: " + e.GetType().Name + ": " + e.Message);
                    return;
                }
                if (!written)
                {
                    Fail(channel.command + " read request could not be sent");
                    return;
                }
            }

            if (!meter.required && !account.required)
            {
                holdUntil = now + holdSeconds;
                Phase = BallyClearPeriodPhase.Holding;
                Message = "Local snapshot captured; holding before commit";
            }
            else
            {
                Phase = BallyClearPeriodPhase.AwaitingReplies;
                Message = "Waiting for this operation's fresh device replies";
            }
        }

        private bool RequiredDeviceRepliesComplete()
        {
            if (meter.required && !meter.replyReceived) return false;
            if (account.required && !account.replyReceived) return false;
            return true;
        }

        private bool ValidateFreshness(float now, out string error)
        {
            error = null;
            ReplyChannel[] channels = { meter, account };
            for (int i = 0; i < channels.Length; ++i)
            {
                ReplyChannel channel = channels[i];
                if (!channel.required) continue;
                if (!channel.replyReceived)
                {
                    error = channel.command + " reply is missing";
                    return false;
                }
                if (channel.receivedAt > now + 0.001f || channel.receivedAt < channel.sentAt - 0.001f)
                {
                    error = channel.command + " receive time is outside this operation";
                    return false;
                }
                float age = now - channel.receivedAt;
                if (channel.command == BallyClearPeriodRules.MeterCommand)
                    age += unchecked((uint)channel.replyData[3]) / 1000f;
                if (age > channel.maxAge)
                {
                    error = channel.command + " data age " + age.ToString("0.000") +
                        "s exceeds " + channel.maxAge.ToString("0.000") + "s";
                    return false;
                }
            }
            return true;
        }

        public bool NotifyReply(int command, int source, int target, int[] data,
            float receivedAt, float now)
        {
            if (!IsActive) return false;
            ReplyChannel channel = command == BallyClearPeriodRules.MeterCommand ? meter :
                command == BallyClearPeriodRules.AccountCommand ? account : null;
            if (channel == null) return false;

            if (Phase == BallyClearPeriodPhase.Draining)
            {
                if (channel.waitingLegacy)
                {
                    channel.waitingLegacy = false;
                    if (!meter.waitingLegacy && !account.waitingLegacy)
                    {
                        Phase = BallyClearPeriodPhase.Isolating;
                        isolationUntil = now + isolationSeconds;
                        Message = "Isolating read channel before sending Clear Period queries";
                    }
                    return true;
                }
                Fail("unexpected " + command + " reply while draining; attribution is ambiguous");
                return false;
            }

            if (Phase == BallyClearPeriodPhase.Isolating)
            {
                Fail("late or unsolicited " + command + " reply during isolation window");
                return false;
            }

            if (Phase == BallyClearPeriodPhase.Holding)
            {
                Fail("late or duplicate " + command + " reply before commit; attribution is ambiguous");
                return false;
            }

            if (Phase != BallyClearPeriodPhase.AwaitingReplies) return false;
            if (!channel.required)
            {
                Fail("unexpected " + command + " reply for an unconfigured source");
                return false;
            }
            if (channel.replyReceived)
            {
                Fail("multiple " + command + " replies for one in-flight request; attribution is ambiguous");
                return false;
            }
            if (receivedAt > now + 0.001f || receivedAt < channel.sentAt - 0.001f)
            {
                Fail(command + " reply receive time precedes this operation's request");
                return false;
            }

            string error;
            bool valid = command == BallyClearPeriodRules.MeterCommand
                ? BallyClearPeriodRules.TryValidateMeterReply(source, target, data, out error)
                : BallyClearPeriodRules.TryValidateAccountReply(source, target, data, out error);
            if (!valid)
            {
                Fail(error + "; Clear Period rejected incomplete/invalid snapshot");
                return false;
            }

            int[] copy = new int[data.Length];
            Array.Copy(data, copy, data.Length);
            channel.replyData = copy;
            channel.receivedAt = receivedAt;
            channel.replyReceived = true;

            if (command == BallyClearPeriodRules.MeterCommand)
            {
                Snapshot.meterPresent = true;
                Snapshot.meterData = copy;
                Snapshot.meterReceivedAt = receivedAt;
            }
            else
            {
                Snapshot.accountPresent = true;
                Snapshot.accountData = copy;
                Snapshot.accountReceivedAt = receivedAt;
            }

            if (RequiredDeviceRepliesComplete())
            {
                holdUntil = now + holdSeconds;
                Phase = BallyClearPeriodPhase.Holding;
                Message = "Replies received; holding before commit";
            }
            return true;
        }

        public bool Cancel(string reason)
        {
            if (!IsActive) return false;
            Phase = BallyClearPeriodPhase.Cancelled;
            Message = string.IsNullOrEmpty(reason) ? "Clear Period cancelled" : reason;
            Snapshot = null;
            return true;
        }

        private void Fail(string reason)
        {
            Phase = BallyClearPeriodPhase.Failed;
            Message = string.IsNullOrEmpty(reason) ? "Clear Period failed" : reason;
            Snapshot = null;
        }
    }
}
