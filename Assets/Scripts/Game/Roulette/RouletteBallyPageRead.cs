#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Hal;
using SBoxApi;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private static long BatchClock => (long)(Time.realtimeSinceStartup * 1000.0);
        private int[] pageHello;
        private long pageConnection, helloTime, pageInstance, pageSerial, pageSequence, nextPageRead;
        private BallyCardPageDependencyRow pageRow;
        private BallyPageBatch pageRead;
        private BallyBatchSnapshot pageShown;
        private readonly HashSet<int> pageIssued = new HashSet<int>();
        private readonly HashSet<int> pageReissued = new HashSet<int>();
        private ulong pageRevision;
        private SBoxRoulettePhase pagePhase;
        private string pageError, pageScope, pageClearResult;
        private bool pageClearing, pageDetails;
        private int detailPage;
        private Text pageProgress;
        private long pageDeadline;
        private int pageRetries;

        private void PageLog(string action)
        {
            Debug.Log("BALLY_BATCH id=" + pageSerial + " conn=" + pageConnection +
                " view=" + pageInstance + " key=" + pageRow?.PageKey + " ms=" + BatchClock +
                " frame=" + Time.frameCount + " " + action);
        }

        private void CancelPageRead()
        {
            if (pageRow != null) PageLog("leave");
            pageRead?.Cancel(BatchClock, "leave");
            pageRead = null;
            pageRow = null;
            pageShown = null;
            pageProgress = null;
            pageScope = pageClearResult = pageError = null;
            pageDetails = pageClearing = false;
            pageTexts = null;
        }

        private void EnterPageRead(string path)
        {
            if (cabinetNodes.Values.Any(n => MenuParent(n.path) == path)) return;
            pageRow = BallyCardPageDependencyCatalog.ForLeaf(BallyLeafName(path));
            if (pageRow == null) return;
            ++pageInstance;
            StartPageRead();
        }

        private void StartPageRead(bool realign = false)
        {
            long now = BatchClock;
            if (!realign) { pageDeadline = now + 8000; pageRetries = 0; }
            pageError = null;
            pageIssued.Clear();
            pageReissued.Clear();
            pageRead = new BallyPageBatch(boardIdentity + "-" + pageConnection, pageInstance.ToString(),
                cabinetPath, ++pageSerial, now, Math.Max(1L, pageDeadline - now),
                BallyCardPageDependencyCatalog.CreateBatchDefinitions(pageRow.PageKey));
            pageRevision = board?.State?.Revision ?? 0;
            pagePhase = board?.State?.Phase ?? default(SBoxRoulettePhase);
            PageLog("start required=" + string.Join(",", pageRow.CardCommands) + " clear=" + pageClearing);
            if (pageHello != null && pageRow.CardCommands.Contains(20100))
                SubmitPage(20100, 2, 1, pageHello, helloTime);
        }

        private void ReceivePagePush(SBoxPacket p)
        {
            if (pageRead != null && pageRead.State == BallyBatchState.Loading &&
                pageRow.CardCommands.Contains(p.cmd))
                SubmitPage(p.cmd, p.source, p.target, p.data, BatchClock);
        }

        private void ReceivePageState(int[] words)
        {
            if (pageRead != null && pageRead.State == BallyBatchState.Loading &&
                pageRow.CardCommands.Contains(20105))
                SubmitPage(20105, 2, 1, words, BatchClock);
        }

        private void SubmitPage(int cmd, int source, int target, int[] data, long at)
        {
            string id = "cmd" + cmd + ":primary";
            if (!pageRead.PendingIds.Contains(id)) return;
            string detail;
            var result = pageRead.Submit(new BallyBatchReply { Command = cmd, Source = source,
                Target = target, Data = data, DependencyId = id, ReceivedMs = at,
                ReceiveSequence = ++pageSequence }, BatchClock, out detail);
            PageLog("rx=" + cmd + " words=" + data.Length + " seq=" + pageSequence + " result=" + result +
                " pending=" + string.Join(",",pageRead.PendingIds) + " " + detail);
        }

        private void SendPageRead(int cmd)
        {
            if (SBoxIOStream.ReadPending(cmd) || !pageIssued.Add(cmd)) return;
            var owner = pageRead;
            try
            {
                var query = new SBoxPacket(cmd, 1, 2, cmd == 20016 || cmd == 20002 ? 2 : 1);
                if (!SBoxIOStream.WritePageRead(query, p =>
                {
                    if (owner != pageRead || owner.State != BallyBatchState.Loading) return;
                    SubmitPage(p.cmd, p.source, p.target, p.data, BatchClock);
                })) pageError = "Write failed " + cmd;
                PageLog("request=" + cmd);
            }
            catch (Exception ex) { pageError = "Read failed " + cmd + " " + ex.GetType().Name; }
        }

        private void FailPage(string reason)
        {
            PageLog("failed " + reason);
            pageRead?.Cancel(BatchClock, reason);
            pageShown = null;
            pageRead = null;
            pageError = reason;
            pageDetails = pageClearing = false;
            ballyConfirm = "";
            DrawCabinetPage();
        }

        private void TickPageRead()
        {
            if (pageRow == null || !CabinetMenuActive) return;
            long now = BatchClock;
            if (pageError != null && pageRead == null) return;
            if (pageRead != null && pageRead.PagePath != cabinetPath) { CancelPageRead(); return; }
            if (boardPaused || !BoardFresh || pageHello == null || !SBoxIdea.Ready() || !SBoxSandbox.Ready() ||
                Time.realtimeSinceStartup - SBoxIdea.LastStatusTime > 3f ||
                Time.realtimeSinceStartup - SBoxSandbox.LastStatusTime > 3f)
            { FailPage("Board offline or stale"); return; }
            if (pageShown != null && (now >= pageShown.ValidUntilMs ||
                (pageRow.CardCommands.Contains(20105) && (pageRevision != board.State.Revision || pagePhase != board.State.Phase))))
            {
                pageShown = null;
                pageDetails = false;
                ballyConfirm = "";
                DrawCabinetPage();
            }
            if (pageRead == null)
            {
                if (now < nextPageRead) return;
                StartPageRead();
            }
            if (pageError != null) { FailPage(pageError); return; }
            if (pageRow.CardCommands.Contains(20105) &&
                (pageRevision != board.State.Revision || pagePhase != board.State.Phase))
            {
                if (pageClearing || pageRetries++ > 0 || now >= pageDeadline)
                { FailPage("Board revision changed"); return; }
                pageRead.Cancel(now, "revision changed");
                pageShown = null;
                pageDetails = false;
                ballyConfirm = "";
                StartPageRead(true);
                DrawCabinetPage();
            }
            pageRead.Tick(now);
            if (pageRead.State == BallyBatchState.Failed)
            { FailPage(pageRead.FailureReason + " " + string.Join(", ", pageRead.PendingIds).Replace("cmd","").Replace(":primary","")); return; }
            if (pageRead.State == BallyBatchState.Loading)
            {
                foreach (int cmd in pageRow.CardCommands)
                {
                    if (cmd == 20100 || cmd == 20105 || cmd == 20001 || cmd == 40001) continue;
                    if (!pageRead.PendingIds.Contains("cmd" + cmd + ":primary")) continue;
                    if (pageIssued.Contains(cmd) && !SBoxIOStream.ReadPending(cmd) &&
                        now - pageRead.StartedMs >= 4000 && !pageClearing && pageReissued.Add(cmd))
                    { PageLog("retry=" + cmd); pageIssued.Remove(cmd); }
                    SendPageRead(cmd);
                    if (pageError != null) { FailPage(pageError); return; }
                }
                if (pageProgress != null)
                    pageProgress.text = (pageClearing ? "Checking new period baseline" : "Reading card") +
                        "   " + pageRead.ReceivedCount + " / " + pageRow.CardCommands.Length +
                        "\nWaiting for " + string.Join(", ", pageRead.PendingIds).Replace("cmd","").Replace(":primary","");
                return;
            }
            if (pageRead.State != BallyBatchState.Ready) return;
            var snapshot = pageRead.Snapshot;
            if (snapshot == null || now >= snapshot.ValidUntilMs ||
                snapshot.PagePath != cabinetPath || snapshot.ConnectionGeneration != boardIdentity + "-" + pageConnection)
            { FailPage("Expired or changed board"); return; }
            var config = Words(snapshot, 20002);
            if (config != null && config[0] != 0) { FailPage("Configuration rejected"); return; }
            pageScope = config == null || pageHello == null ? null : "board/" + boardIdentity + "/" + config[6] + "/" + config[7] +
                "/" + pageHello[4] + "/" + pageHello[5] + "/" + pageHello[7] + "/" + pageHello[8] +
                "/" + board.State.DenominationIndex + "/" + config[11];
            if (pageClearing)
            {
                try { pageClearResult = CommitPageBaseline(snapshot) ?? "Period saved"; }
                catch (Exception ex) { pageClearResult = "Clear failed " + ex.GetType().Name; }
                finally { pageClearing = false; }
            }
            bool redraw = ReportChanged(pageShown, snapshot);
            pageShown = snapshot;
            pageRead = null;
            nextPageRead = now + (pageRow.CardCommands.Contains(20105) ? 250 : 1500);
            BindPublishedReport(snapshot);
            PageLog("publish last=" + snapshot.Entries.Max(e => e.ReceivedMs) + " scope=" + (pageDetails ? "details" : "report"));
            if (pageDetails) UpdateCardRows();
            else if (redraw) DrawCabinetPage();
            PageLog("visible page=" + (pageDetails ? detailPage : cabinetPage) +
                " rows=" + cabinetScreen.GetComponentsInChildren<Text>().Length + " redraw=" + redraw);
        }

        // Same business data keeps the existing buttons and scroll positions.
        private static bool ReportChanged(BallyBatchSnapshot previous, BallyBatchSnapshot next)
        {
            if (previous == null || previous.PagePath != next.PagePath) return true;
            foreach (var entry in next.Entries)
            {
                var old = previous.Find(entry.DependencyId);
                if (old == null || old.BusinessValid != entry.BusinessValid) return true;
                var left = old.Data;
                var right = entry.Data;
                if (left.Count != right.Count) return true;
                for (int i=0; i<right.Count; i++)
                {
                    if (entry.Command == 20105 && (i == 3 || i == 4)) continue;
                    if (entry.Command == 40001 && i != 5 && i != 6 && i != 10 && i != 11) continue;
                    if (entry.Command == 20509 && i == 3) continue;
                    if (left[i] != right[i]) return true;
                }
            }
            return false;
        }

        private void BindPublishedReport(BallyBatchSnapshot snapshot)
        {
            string error;
            float now = Time.unscaledTime;
            ballyCardAccountState.Clear();
            ballyCardStatusState.Clear();
            ballyMeterState.Clear();
            foreach (var entry in snapshot.Entries)
            {
                switch (entry.Command)
                {
                    case 20016: ballyCardAccountState.TryAccept(entry.RawData, now, out error); break;
                    case 20001: ballyCardStatusState.TryAcceptLive(entry.RawData, now, out error); break;
                    case 20509:
                        if (entry.BusinessValid)
                            ballyMeterState.TryAcceptFrame(entry.RawData,
                                now - (BatchClock - entry.ReceivedMs) / 1000f, out error);
                        break;
                }
            }
        }

        private void BeginReportClear()
        {
            if (pageClearing || pageDetails || pageShown == null || ballyConfirm != "clearPeriod" ||
                pageRow.PageKey != "ClearPeriod" || BatchClock >= pageShown.ValidUntilMs) return;
            pageRead?.Cancel(BatchClock, "exclusive clear");
            pageShown = null;
            ballyConfirm = "";
            pageClearing = true;
            pageClearResult = null;
            StartPageRead();
            DrawCabinetPage();
        }

        private static int[] Words(BallyBatchSnapshot snapshot, int cmd)
        {
            var entry = snapshot.Find("cmd" + cmd + ":primary");
            return entry == null ? null : entry.Data.ToArray();
        }

        private string CommitPageBaseline(BallyBatchSnapshot snapshot)
        {
            string error;
            var meters = Words(snapshot,20509);
            var account = Words(snapshot,20016);
            if (!pageClearing || cabinetPath != "/Accounting/Clear Period Accounting" || cabinetLevel <= 0 ||
                board.Busy || cabinetIntent != null || BatchClock >= snapshot.ValidUntilMs ||
                snapshot.Entries.Any(e => !e.BusinessValid) || (Words(snapshot,20001)[0] & 15) != 0 ||
                SBoxIdea.NeedActivated() != 0 || !SBoxIdea.IsMachineIdReady()) return "Clear blocked by card state";
            if (!BallyClearPeriodRules.TryValidateMeterReply(2,1,meters,out error) ||
                !BallyClearPeriodRules.TryValidateAccountReply(2,1,account,out error)) return error;
            var decoded = BallyCardFieldSources.DecodeGameAccount(account);
            if (!decoded.StructuralValid || decoded.HasDuplicatePlayerIds || decoded.HasNonContiguousOrOutOfOrderIds) return "Ambiguous player records";
            return BallyClearPeriodCommit(new BallyClearPeriodSnapshot {
                required = BallyClearPeriodConfiguredSources(), meterPresent = true, accountPresent = true,
                meterData = meters, accountData = account });
        }
    }
}
#endif
