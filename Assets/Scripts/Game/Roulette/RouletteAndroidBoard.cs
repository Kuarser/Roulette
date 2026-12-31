#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Hal;
using SBoxApi;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private SBoxRouletteSession board;
        private float boardPoll;
        private bool boardOnline;
        private bool boardHelloReady;
        private uint boardChip = 1;
        private string boardChipContext;
        private string boardMessage;
        private SBoxRouletteState displayedBoardState;
        private bool? boardSpotInput;
        private float lastBoardReply = float.NegativeInfinity;
        private bool boardPaused;
        private bool boardLoggedSnapshot;
        private bool BoardFresh => boardOnline && boardHelloReady && board?.State != null &&
            board.State.Ready && board.State.Status == 0 &&
            Time.realtimeSinceStartup - lastBoardReply <= 5f;
        private bool BoardControlsReady => BoardFresh && !boardPaused && !PcGameOrdinaryInputBlocked &&
            !CabinetMenuActive && SBoxIdea.Ready() && SBoxSandbox.Ready() &&
            Time.realtimeSinceStartup - SBoxIdea.LastStatusTime <= 3f &&
            Time.realtimeSinceStartup - SBoxSandbox.LastStatusTime <= 3f;
        private bool BoardInputAllowed => BoardControlsReady && SBoxIdea.NeedActivated() == 0;

        // Selecting a chip changes only the local selector, never the board wager.
        private bool CanSelectDeckChip => BoardControlsReady && BoardInfoAvailable &&
            !cabinetStarting && !gameInfoOptionsOpen && paysPage < 0 && !board.Busy &&
            !boardAutoplay && boardChipContext != null &&
            (board.State.Phase == SBoxRoulettePhase.Betting ||
             board.State.Phase == SBoxRoulettePhase.Result ||
             board.State.Phase == SBoxRoulettePhase.Settled);

        private void BoardStatus(string message)
        {
            if (boardMessage != message) Debug.Log("ROULETTE_SBOX: " + message);
            boardMessage = message;
        }

        private void BoardHello(SBoxRouletteHello hello)
        {
            if (!hello.BusinessSessionReady)
            {
                DropBoard();
                BoardStatus("SBox roulette unavailable. Hello status " + hello.Result);
                return;
            }
            string file = Path.Combine(Application.persistentDataPath, "sbox-board-id.txt");
            string id = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z"))
            {
                BoardStatus("SBox ready. Configure the physical board ID in sbox-board-id.txt");
                return;
            }
            boardIdentity = id;
            pageConnection++;
            pageHello = new[] {hello.Result, SBoxRouletteWire.Version, unchecked((int)hello.RequestId),
                unchecked((int)(hello.RequestId >> 32)), hello.MathRevision, hello.Profile, hello.Capabilities,
                hello.PlayerIndex, unchecked((int)hello.CoinValue), unchecked((int)hello.LedgerCredit),
                hello.MaximumSpotBet, hello.MaximumTotalBet, hello.RecordCount, 1};
            helloTime = BatchClock;
            boardMaximumTotal = hello.MaximumTotalBet;
            boardCoinValue = hello.CoinValue;
            ballyHelloCaptured = true;
            ballyHelloMathRevision = hello.MathRevision;
            ballyHelloProfile = hello.Profile;
            ballyHelloCapabilities = hello.Capabilities;
            ballyHelloMaximumSpotBet = hello.MaximumSpotBet;
            ballyHelloMaximumTotalBet = hello.MaximumTotalBet;
            ballyHelloRecordCount = hello.RecordCount;
            ballyHelloCoinValue = hello.CoinValue;
            boardPromptSnapshot = null;
            LoadCabinetIntent();
            boardHistory = null;
            boardSnapshotSeen = wheelMotionReady = false;
            boardFeatureKey = "roulette-rcg-" + id;
            board = new SBoxRouletteSession(new SBoxRouletteFileStore(Path.Combine(
                Application.persistentDataPath, "roulette-" + id + ".pending")));
            board.Failure += BoardStatus;
            board.StateChanged += BoardStateReceived;
            board.SnapshotAccepted += ReceivePageState;
            board.Completed += BoardFeatureReceipt;
            board.Completed += BoardTableReceipt;
            boardHelloReady = true;
            BoardStatus("Reading SBox roulette state");
            board.Refresh();
        }

        private void BoardStateReceived(SBoxRouletteState state)
        {
            lastBoardReply = Time.realtimeSinceStartup;
            if (!boardLoggedSnapshot && state.Ready && state.Status == 0)
            {
                boardLoggedSnapshot = true;
                Debug.Log("ROULETTE_ENGINE: board snapshot revision=" + state.Revision +
                    " phase=" + state.Phase + " denominationIndex=" + state.DenominationIndex +
                    " activation=" + SBoxIdea.NeedActivated());
            }
            if (awaitingCabinetSnapshot && state.Status==0 && state.Ready && !board.Busy)
            {
                File.Delete(CabinetFile);
                cabinetIntent=null;
                awaitingCabinetSnapshot=false;
            }
            if (state.Status != 0) boardAutoplay = false;
            if (state.Ready && state.Status == 0)
            {
                RestoreBoardChipSelection(state);
                UpdateBoardPromptSchedule(state);
            }
            UpdateBoardOutcome(state);
            if (!state.Ready || state.Status != 0)
                BoardStatus("SBox status " + state.Status + ", ready " + state.Ready);
            else if (state.Phase == SBoxRoulettePhase.Result)
                BoardStatus("Result " + state.Pocket + "    Win " + state.UnpaidWin + "    Touch the table or NEXT");
            else
                BoardStatus("SBox " + state.Phase);
        }

        private void OnApplicationPause(bool paused)
        {
            boardPaused = paused;
            if (paused) { ResetDeckContact(); lastBoardReply = float.NegativeInfinity; StopDeckActions(); }
            if (paused) CancelBoardTouches();
            if (paused && CabinetMenuActive) CloseCabinetMenu();
        }
        private void DropBoard()
        {
            if (CabinetMenuActive) CloseCabinetMenu();
            ResetDeckContact();
            StopDeckActions();
            pageHello = null;
            if (board != null) board.SnapshotAccepted -= ReceivePageState;
            boardHelloReady = false;
            boardLoggedSnapshot = false;
            lastBoardReply = float.NegativeInfinity;
            ballyHelloCaptured = false;
            boardChipContext = null;
            ApplyBoardChipSelection(0);
            afterBoardNext = null;
            requestedDenom = 0;
            CancelBoardTouches();
            RemoveTouchPreview(pendingBoardSpot, pendingBoardChip);
            pendingBoardSpot = -1;
            boardWheelPlaying = false;
            boardWinAnimationPending = false;
            boardWinPresentationTimestamp = -1;
            boardWinRollDurationMs = 0;
            boardWinDetailsState = null;
            boardWinCycle = null;
            ResetBoardBonusUi();
            if (board != null) board.Dispose();
            board = null;
            SBoxIdea.RouletteCancelHelloWait();
        }

        private RectTransform[] cabinetStartupPanels;
        private Text[] cabinetStartupLabels;
        private bool cabinetStarting;

        private void CreateCabinetStartupUi()
        {
            if (!IsRk3576Sbox && !useBoardSession) return;
            // 与编辑器 Tools/Roulette/跳过 SBox 硬件检测 共用 SBoxDevSkip 开关：
            // 打开后机柜直接进入游戏本体，不创建“等待板卡”遮罩、也不进入 cabinetStarting。
            if (global::SBoxDevSkip.Enabled)
            {
                Debug.Log("ROULETTE_STARTUP: skipped by SBoxDevSkip, gameplay visible");
                return;
            }
            cabinetStarting = true;
            var screens = new[] { portraitCanvas, ideckCanvas, topperCanvas };
            cabinetStartupPanels = new RectTransform[screens.Length];
            cabinetStartupLabels = new Text[screens.Length];
            for (int index = 0; index < screens.Length; ++index)
            {
                var panel = UiRect((RectTransform)screens[index].transform, Rect.zero, "Cabinet startup");
                panel.anchorMin = Vector2.zero;
                panel.anchorMax = Vector2.one;
                panel.offsetMin = Vector2.zero;
                panel.offsetMax = Vector2.zero;
                panel.gameObject.AddComponent<Image>().color = new Color32(15, 23, 32, 255);
                var label = UiText(panel, Rect.zero, "Connecting to game board", index == 0 ? 32 : 24,
                    new Color32(222, 228, 234, 255));
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
                label.rectTransform.pivot = new Vector2(.5f, .5f);
                label.rectTransform.anchoredPosition = Vector2.zero;
                label.rectTransform.sizeDelta = new Vector2(590, 88);
                cabinetStartupPanels[index] = panel;
                cabinetStartupLabels[index] = label;
            }
            Debug.Log("ROULETTE_STARTUP: waiting for board");
        }

        private void RefreshCabinetStartup()
        {
            if (!cabinetStarting) return;
            if (BoardFresh && board.CanSend)
            {
                cabinetStarting = false;
                foreach (var panel in cabinetStartupPanels) panel.gameObject.SetActive(false);
                Debug.Log("ROULETTE_STARTUP: board ready, gameplay visible");
                return;
            }

            string status = boardHelloReady ? "Restoring game state" : "Connecting to game board";
            if (!boardHelloReady && boardMessage != null && boardMessage.StartsWith("SBox ready."))
                status = boardMessage;
            foreach (var label in cabinetStartupLabels)
                if (label.text != status) label.text = status;
        }

        private void ServiceBoard()
        {
            // 无硬件模式（与 Tools/Roulette/跳过 SBox 硬件检测 同一开关）：
            // 不轮询/握手 SBox 板卡，也不调用 DropBoard，游戏本体直接使用本地局与本地面板输入。
            if (!useBoardSession || boardPlayLabel == null) return;
            try
            {
                if (Time.unscaledTime >= boardPoll)
                {
                    boardPoll = Time.unscaledTime + 2f;
                    boardOnline = SBoxIOStream.Init() && SBoxIOStream.Connected();
                    if (!boardOnline)
                    {
                        DropBoard();
                        BoardStatus("Waiting for SBox algorithm board (IDEA address 2)");
                        return;
                    }
                }
                if (boardTouches.Count > 0 && Time.unscaledTime > boardTouchDeadline)
                {
                    CancelBoardTouches();
                    BoardStatus("Unsent bets expired while waiting for the board");
                }
                SBoxIOStream.Dispatch();
                if (!boardOnline) return;
                if (board != null)
                {
                    board.Tick(Time.unscaledDeltaTime);
                    if (!BoardInputAllowed)
                    {
                        StopDeckActions();
                        CancelBoardTouches();
                        afterBoardNext = null;
                        requestedDenom = 0;
                    }
                    else ServiceDeckActions();
                }
                else if (Time.unscaledTime >= boardHelloRetry)
                {
                    boardHelloRetry = Time.unscaledTime + 3f;
                    SBoxIdea.RouletteCancelHelloWait();
                    if (SBoxIdea.RouletteGetHello(89) == 0)
                        BoardStatus("Unable to send SBox handshake");
                    else if (boardMessage == null || !boardMessage.StartsWith("SBox ready"))
                        BoardStatus("Waiting for SBox roulette handshake 20100");
                }
            }
            catch (Exception error)
            {
                DropBoard();
                boardOnline = false;
                BoardStatus("SBox: " + error.Message);
            }
        }
        private float boardHelloRetry;
        private bool BoardCanAct => BoardInputAllowed && !cabinetStarting && !gameInfoOptionsOpen && paysPage < 0 && BoardInfoAvailable && board.CanSend;
        private bool BoardInfoAvailable => BoardFresh && !CabinetMenuActive &&
            !boardWheelPlaying && cabinetIntent == null && deckConfirm == DeckConfirm.None;
        private bool BoardCanBet => BoardCanAct && board.State.Phase == SBoxRoulettePhase.Betting;

        private enum DeckConfirm { None, Collect, Service, Auto }
        private DeckConfirm deckConfirm;
        private float deckDeadline, cabinetPoll;
        private bool boardAutoplay;
        private string boardIdentity;
        private Button capturedBoardDeck;
        [Serializable] private sealed class CabinetIntent
        {
            public string token, operation, revision;
            public long amount;
        }
        private CabinetIntent cabinetIntent;
        private bool awaitingCabinetSnapshot;
        private string CabinetFile => Path.Combine(Application.persistentDataPath, "cabinet-" + boardIdentity + ".json");
        private void LoadCabinetIntent()
        {
            awaitingCabinetSnapshot=false;
            if (!File.Exists(CabinetFile)) { cabinetIntent = null; return; }
            cabinetIntent = JsonUtility.FromJson<CabinetIntent>(File.ReadAllText(CabinetFile));
            if (cabinetIntent == null || string.IsNullOrEmpty(cabinetIntent.token))
                throw new InvalidDataException("Unresolved cabinet receipt");
        }
        private static AndroidJavaObject CabinetActivity()
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                return player.GetStatic<AndroidJavaObject>("currentActivity");
        }
        private void StartCabinetAction(string operation, long amount)
        {
            if (!BoardCanAct || cabinetIntent != null) return;
            using (var activity = CabinetActivity())
            {
                if (!activity.Call<bool>("hasCabinetOwner")) { BoardStatus("Cabinet service unavailable"); return; }
                var intent = new CabinetIntent {token=Guid.NewGuid().ToString("N"),operation=operation,
                    revision=board.State.Revision.ToString(),amount=amount};
                string tmp = CabinetFile + ".tmp";
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(intent));
                using (var file = File.Create(tmp)) { file.Write(bytes,0,bytes.Length); file.Flush(true); }
                File.Move(tmp,CabinetFile);
                cabinetIntent=intent;
                activity.Call("submitCabinetAction",boardIdentity,intent.token,operation,amount,intent.revision);
            }
        }
        private void ServiceCabinetIntent()
        {
            if (!board.CanSend || Time.unscaledTime < cabinetPoll) return;
            cabinetPoll=Time.unscaledTime+1;
            using (var activity=CabinetActivity())
            {
                int result=activity.Call<int>("cabinetActionReceipt",boardIdentity,cabinetIntent.token);
                if (result==3 && board.State.Revision.ToString()==cabinetIntent.revision)
                {
                    activity.Call("submitCabinetAction",boardIdentity,cabinetIntent.token,cabinetIntent.operation,
                        cabinetIntent.amount,cabinetIntent.revision);
                    return;
                }
                if (result!=1 && result!=2) { BoardStatus("Waiting for cabinet receipt"); return; }
                if (result==1 && cabinetIntent.operation=="FeatureHandpay" &&
                    board.State.Phase==SBoxRoulettePhase.FeatureOffer)
                {
                    if (board.State.Revision.ToString()==cabinetIntent.revision) board.CancelFeature();
                    else BoardStatus("Attendant payout revision mismatch");
                    return;
                }
                awaitingCabinetSnapshot=board.Refresh();
                if (result==2) BoardStatus("Cabinet request declined");
            }
        }
        private void StopDeckActions()
        {
            boardAutoplay=false;
            deckConfirm=DeckConfirm.None;
            capturedBoardDeck=null;
        }
        private void ServiceDeckActions()
        {
            if (cabinetIntent!=null) { ServiceCabinetIntent(); return; }
            if (deckConfirm!=DeckConfirm.None && Time.unscaledTime>=deckDeadline) deckConfirm=DeckConfirm.None;
            if (!boardAutoplay || !BoardCanAct) return;
            var state=board.State;
            if (state.Status!=0 || state.TotalBet==0) { boardAutoplay=false; return; }
            if (state.Phase==SBoxRoulettePhase.Result || state.Phase==SBoxRoulettePhase.Settled)
                boardAutoplay=board.NextRound();
            else if (BoardCanBet && state.TotalBet<=state.AvailableCredits) boardAutoplay=board.Spin();
            else boardAutoplay=false;
        }
        private void BoardDeckReleased(Button hit)
        {
            if (hit==ideckAutoPlayButton && boardAutoplay) { boardAutoplay=false; return; }
            if (!BoardCanBet && !BoardResultTable) return;
            if (hit==ideckCashoutButton) deckConfirm=DeckConfirm.Collect;
            if (hit==ideckServiceButton) deckConfirm=DeckConfirm.Service;
            if (hit==ideckAutoPlayButton) deckConfirm=DeckConfirm.Auto;
            if (deckConfirm!=DeckConfirm.None) { boardAutoplay=false; deckDeadline=Time.unscaledTime+15; }
        }
        private void BoardConfirmPressed(Button hit)
        {
            var action=deckConfirm;
            bool yes=(action==DeckConfirm.Auto && hit==ideckAutoYesButton) ||
                (action==DeckConfirm.Collect && hit==ideckCollectYesButton) ||
                (action==DeckConfirm.Service && hit==ideckServiceYesButton);
            bool no=hit==ideckAutoNoButton || hit==ideckServiceNoButton || hit==ideckCollectNoButton;
            if (!yes && !no) return;
            deckConfirm=DeckConfirm.None;
            if (!yes || !BoardCanAct) return;
            if (action==DeckConfirm.Auto) boardAutoplay=board.State.TotalBet>0;
            if (action==DeckConfirm.Service) StartCabinetAction("ServiceRelease",0);
            if (action==DeckConfirm.Collect)
            {
                using (var activity=CabinetActivity())
                    if (!activity.Call<bool>("hasCabinetOwner")) { BoardStatus("Cabinet service unavailable"); return; }
                if ((long)board.State.Credit+board.State.UnpaidWin==0) return;
                if (BoardResultTable) BoardTableAction(() => StartCabinetAction("CashOut",board.State.Credit));
                else if (board.State.Credit>0) StartCabinetAction("CashOut",board.State.Credit);
            }
        }

        private Action afterBoardNext;
        private int pendingBoardSpot = -1;
        private uint pendingBoardChip;
        private int requestedDenom, initialDenom;
        private void SelectNextBoardDenom(int current)
        {
            int next = current % SBoxRouletteState.DenominationCents.Length + 1;
            requestedDenom = next != initialDenom && board.SelectDenomination(next) ? next : 0;
        }
        private readonly Queue<KeyValuePair<int,uint>> boardTouches = new Queue<KeyValuePair<int,uint>>();
        private bool waitingForBetting;
        private float boardTouchDeadline;
        private bool CanTouchBoardSpot => BoardCanBet || BoardResultTable ||
            (BoardInputAllowed && board.Busy && (pendingBoardSpot >= 0 || waitingForBetting) &&
             boardOnline && !CabinetMenuActive && !gameInfoOptionsOpen && paysPage < 0 &&
             !boardAutoplay && !boardWheelPlaying && deckConfirm == DeckConfirm.None && cabinetIntent == null);

        private void CancelBoardTouches()
        {
            while (boardTouches.Count > 0)
            {
                var touch = boardTouches.Dequeue();
                RemoveTouchPreview(touch.Key, touch.Value);
            }
            waitingForBetting = false;
        }

        private readonly Dictionary<int, uint> previewAmounts = new Dictionary<int, uint>();
        private PictureLabel boardMarkerAmount;

        private uint VisibleBoardAmount(int spot)
        {
            uint confirmed = 0, pending;
            if (board != null && board.State != null) board.State.Bets.TryGetValue(100 + spot, out confirmed);
            previewAmounts.TryGetValue(spot, out pending);
            return confirmed + pending;
        }

        private void RemoveTouchPreview(int spot, uint chip)
        {
            uint amount;
            if (!previewAmounts.TryGetValue(spot, out amount)) return;
            if (amount <= chip) previewAmounts.Remove(spot);
            else previewAmounts[spot] = amount - chip;
            DrawBoardStack(spot, VisibleBoardAmount(spot));
        }

        private bool CanAffordBoardTouch()
        {
            var state = board.State;
            long available = state.AvailableCredits;
            if (state.Phase == SBoxRoulettePhase.Result) available += state.UnpaidWin;
            long reserved = state.TotalBet + (long)(pendingBoardSpot >= 0 ? pendingBoardChip : 0);
            foreach (var touch in boardTouches) reserved += touch.Value;
            return available - reserved >= boardChip;
        }

        private void PlaceBoardTouch(int spot)
        {
            if (!CanTouchBoardSpot || boardAutoplay || !CanAffordBoardTouch()) return;
            if (boardTouches.Count >= 32) { BoardStatus("Waiting for previous bets"); return; }
            if (boardTouches.Count == 0) boardTouchDeadline = Time.unscaledTime + 2f;
            boardTouches.Enqueue(new KeyValuePair<int,uint>(spot, boardChip));
            uint previous;
            previewAmounts.TryGetValue(spot, out previous);
            previewAmounts[spot] = previous + boardChip;
            DrawBoardStack(spot, VisibleBoardAmount(spot));
            if (BoardResultTable)
            {
                waitingForBetting = board.NextRound();
                if (!waitingForBetting) CancelBoardTouches();
            }
            else SendBoardTouch();
        }

        private void SendBoardTouch()
        {
            if (boardTouches.Count == 0 || !BoardCanBet) return;
            var touch = boardTouches.Dequeue();
            boardTouchDeadline = Time.unscaledTime + 2f;
            pendingBoardSpot = touch.Key;
            pendingBoardChip = touch.Value;
            if (board.PlaceBet(100 + touch.Key, touch.Value)) return;
            RemoveTouchPreview(pendingBoardSpot, pendingBoardChip);
            pendingBoardSpot = -1;
            CancelBoardTouches();
        }
        private bool BoardResultTable => BoardCanAct && (board.State.Phase == SBoxRoulettePhase.Result ||
            board.State.Phase == SBoxRoulettePhase.Settled);

        private void BoardTableReceipt(int command, SBoxRouletteState state)
        {
            if (command == 20101 && requestedDenom != 0)
            {
                int attempted = requestedDenom;
                requestedDenom = 0;
                if (state.Status == -12 && BoardCanBet) SelectNextBoardDenom(attempted);
            }
            bool touchReceipt = command == 20101 && (waitingForBetting || pendingBoardSpot >= 0);
            if (command == 20101 && pendingBoardSpot >= 0)
            {
                RemoveTouchPreview(pendingBoardSpot, pendingBoardChip);
                if (state.Status == 0 && pendingBoardSpot < 37) selectedNeighbor = pendingBoardSpot;
                pendingBoardSpot = -1;
            }
            if (touchReceipt)
            {
                waitingForBetting = false;
                if (state.Status == 0 && BoardCanBet) SendBoardTouch();
                else CancelBoardTouches();
            }
            if (command != 20101 || afterBoardNext == null) return;
            var action = afterBoardNext;
            afterBoardNext = null;
            if (state.Status == 0 && BoardCanBet) action();
        }

        private void BoardTableAction(Action action)
        {
            if (BoardCanBet) action();
            else if (BoardResultTable && afterBoardNext == null)
            {
                afterBoardNext = action;
                if (!board.NextRound()) afterBoardNext = null;
            }
        }

        private void ConfigureBoardTable()
        {
            Application.targetFrameRate = 60;
            uiBetMarker.rectTransform.sizeDelta = new Vector2(72, 72);
            boardMarkerAmount = new PictureLabel(uiBetMarker.rectTransform, new Rect(21, 24, 30, 24),
                chipStackFont, "Touch amount", nativeSize: true);
            // Only explicitly board-backed controls receive input on the Android table.
            foreach (Button button in portraitRoot.GetComponentsInChildren<Button>(true))
                button.interactable = false;
            for (int i = 0; i < uiBetButtons.Length; ++i)
            {
                int spot = i;
                var button = uiBetButtons[i];
                var touch = button.GetComponent<RouletteTableRelease>();
                touch.Configure(button, spot, () => PlaceBoardTouch(spot), HideBetMarker, () => ShowBoardBetMarker(spot));
                touch.BoardPreview = ShowBoardBetMarker;
            }
            for (int i = 0; i < chips.Length; ++i)
            {
                int selected = i;
                var button = uiChipButtonStates[i].GetComponent<Button>();
                button.GetComponent<RoulettePointerDownAction>().Configure(button, () => ChooseBoardChip(selected));
            }
            uiDenomTouch.GetComponent<RoulettePointerDownAction>().Configure(uiDenomTouch, () => {
                if (!BoardCanBet || !board.State.CanSelectDenomination || boardAutoplay) return;
                int[] values = SBoxRouletteState.DenominationCents;
                int current = board.State.DenominationIndex > 0 ? board.State.DenominationIndex - 1 :
                    Array.IndexOf(values, (int)boardCoinValue);
                initialDenom = current + 1;
                SelectNextBoardDenom(initialDenom);
            });
            BindBoardSector(uiOrphelinsButton, RouletteSector.Orphelins);
            BindBoardSector(uiTiersButton, RouletteSector.Tiers);
            BindBoardSector(uiVoisinsButton, RouletteSector.Voisins);
            uiNeighborButton.GetComponent<RoulettePointerDownAction>().Configure(uiNeighborButton,
                () => {
                    int pocket = selectedNeighbor;
                    uint chip = boardChip;
                    if (pocket >= 0 && BoardGroupAllowed(RouletteSession.NeighborSpots(pocket)))
                        BoardTableAction(() => board.Neighbors(pocket, chip));
                });
            uiUndoButton.onClick.RemoveAllListeners();
            uiUndoButton.onClick.AddListener(() => { if (BoardCanBet) board.Undo(); });
            uiClearButton.onClick.RemoveAllListeners();
            uiClearButton.onClick.AddListener(() => { if (BoardCanBet) board.Clear(); });
            uiSpinButton.GetComponent<RouletteCapturedMainTouchAction>().enabled = false;
            uiSpinButton.onClick.AddListener(() => {
                if (!BoardCanAct) return;
                if (BoardCanBet && board.State.TotalBet > 0) board.Spin();
                else if (BoardCanBet && board.State.Rounds > 0) board.Repeat();
                else if (board.State.Phase == SBoxRoulettePhase.Result ||
                         board.State.Phase == SBoxRoulettePhase.Settled) board.NextRound();
            });
            boardPlayLabel = UiText((RectTransform)uiSpinButton.transform,
                new Rect(0, 0, 258, 59), "", 32, Color.white);
            boardPlayLabel.raycastTarget = false;
            BuildBoardBonusUi();
            CreateBoardWinUi();
        }
        private void BindBoardSector(Button button, RouletteSector sector)
        {
            button.GetComponent<RoulettePointerDownAction>().Configure(button,
                () => {
                    uint chip = boardChip;
                    if (BoardGroupAllowed(OriginalSectorBets.Spots(sector)))
                        BoardTableAction(() => board.Sector((int)sector, chip));
                });
        }
        private bool BoardGroupAllowed(int[] spots)
        {
            if (BoardCanBet) return true;
            if (!BoardResultTable) return false;
            var state = board.State;
            var profile = RouletteProfile.Load(state.Profile.ToString());
            long total = (long)state.TotalBet + (long)boardChip * spots.Length;
            if (total > (long)state.AvailableCredits + state.UnpaidWin || total > profile.MaximumTotalBet) return false;
            var projected = new System.Collections.Generic.Dictionary<int, uint>(state.Bets);
            foreach (int spot in spots)
            {
                int id = 100 + spot;
                uint previous;
                projected.TryGetValue(id, out previous);
                long next = (long)previous + boardChip;
                var record = profile.Records[id];
                if (next < record.MinimumBet || next > profile.MaximumSpotBet || next % record.BetMultiple != 0) return false;
                projected[id] = (uint)next;
            }
            return true;
        }
        private Text boardPlayLabel;

        private string BoardChipPreference => "roulette-" + boardIdentity + "-chip";

        private void RestoreBoardChipSelection(SBoxRouletteState state)
        {
            string context = state.Profile.ToString() + "/" + state.DenominationIndex.ToString() + "/";
            if (boardChipContext == context) return;
            bool firstSnapshot = boardChipContext == null;
            boardChipContext = context;
            int index = 0;
            if (firstSnapshot)
            {
                string saved = PlayerPrefs.GetString(BoardChipPreference, "");
                if (saved.StartsWith(context, StringComparison.Ordinal) &&
                    int.TryParse(saved.Substring(context.Length), out int restored) &&
                    restored >= 0 && restored < chips.Length)
                    index = restored;
            }
            ApplyBoardChipSelection(index);
            // The original resets the selector when the denomination changes.
            if (!firstSnapshot) SaveBoardChipSelection(index);
        }

        private void SaveBoardChipSelection(int index)
        {
            PlayerPrefs.SetString(BoardChipPreference, boardChipContext + index.ToString());
            PlayerPrefs.Save();
        }

        private void ChooseBoardChip(int index)
        {
            if (boardChipContext == null || !CanTouchBoardSpot || boardAutoplay ||
                index < 0 || index >= chips.Length || boardChip == (uint)chips[index]) return;
            ApplyBoardChipSelection(index);
            SaveBoardChipSelection(index);
        }

        private void ApplyBoardChipSelection(int index)
        {
            boardChip = (uint)chips[index];
            for (int i = 0; i < chips.Length; ++i)
            {
                if (uiChipButtonStates != null) uiChipButtonStates[i].SetSelected(i == index);
                if (ideckChipButtons != null && ideckChipButtons[i])
                    ideckChipButtons[i].GetComponent<RouletteOriginalButtonFrames>().SetSelected(i == index);
            }
        }

        // Store the round cursor and its pockets together so reconnecting or replaying a
        // receipt cannot count a spin twice. Missing rounds cannot be inferred from a snapshot.
        [Serializable]
        private sealed class BoardHistory
        {
            public uint round;
            public System.Collections.Generic.List<int> pockets = new System.Collections.Generic.List<int>();
        }
        private BoardHistory boardHistory;
        private bool boardWheelPlaying;
        private float boardWheelClock;
        private uint boardSeenRound;
        private bool boardSnapshotSeen;

        private void UpdateBoardOutcome(SBoxRouletteState state)
        {
            if (!state.Ready || state.Status != 0) return;
            string key = boardFeatureKey + "-wheel-history";
            if (boardHistory == null)
            {
                boardHistory = PlayerPrefs.HasKey(key) ?
                    JsonUtility.FromJson<BoardHistory>(PlayerPrefs.GetString(key)) : null;
                if (boardHistory == null || boardHistory.pockets == null || boardHistory.round > state.Rounds)
                    boardHistory = new BoardHistory();
                CopyBoardHistory();
            }
            bool fresh = boardSnapshotSeen && state.Rounds > boardSeenRound;
            boardSeenRound = state.Rounds;
            boardSnapshotSeen = true;
            if (boardWheelPlaying || state.Rounds <= boardHistory.round || state.Pocket < 0 || state.Pocket > 36) return;
            if (fresh && state.Phase == SBoxRoulettePhase.Result && BeginWheelPlayback(state.Pocket))
            {
                boardWheelPlaying = true;
                boardWinAnimationPending = state.BaseReturn > 0;
                boardWheelClock = 0;
                PlaySpinAnnouncement();
                return;
            }
            PublishBoardPocket(state);
        }

        private void PublishBoardPocket(SBoxRouletteState state)
        {
            if (state.Rounds <= boardHistory.round) return;
            if (boardHistory.round + 1 != state.Rounds) boardHistory.pockets.Clear();
            boardHistory.round = state.Rounds;
            boardHistory.pockets.Insert(0, state.Pocket);
            if (boardHistory.pockets.Count > HistogramCapacity) boardHistory.pockets.RemoveAt(HistogramCapacity);
            PlayerPrefs.SetString(boardFeatureKey + "-wheel-history", JsonUtility.ToJson(boardHistory));
            PlayerPrefs.Save();
            CopyBoardHistory();
        }

        private void CopyBoardHistory()
        {
            recordedPockets.Clear();
            recordedSnapshots.Clear();
            recordedPockets.AddRange(boardHistory.pockets);
            ++recordedHistoryVersion;
        }

        private void RenderBoardOutcome(SBoxRouletteState state)
        {
            if (!uiBall) return;
            bool hasPocket = state != null && state.Ready && state.Rounds > 0 &&
                state.Pocket >= 0 && state.Pocket <= 36;
            if (!hasPocket)
            {
                uiBall.gameObject.SetActive(false);
                return;
            }
            if (boardWheelPlaying)
            {
                boardWheelClock += Time.unscaledDeltaTime;
                while (boardWheelClock >= .042f && boardWheelPlaying)
                {
                    boardWheelClock -= .042f;
                    if (StepWheelPlayback())
                    {
                        boardWheelPlaying = false;
                        PublishBoardPocket(state);
                        PlayResultVoice(new RoundResult { Pocket = state.Pocket, Returned = state.BaseReturn });
                    }
                }
            }
            uiWheel.rectTransform.localEulerAngles = new Vector3(0, 0, -wheelMainRenderAngle);
            uiSpindle.rectTransform.localEulerAngles = new Vector3(0, 0, -wheelSpindleRenderAngle);
            uiBall.gameObject.SetActive(!boardWheelPlaying || wheelBallVisible);
            Vector2 ball = OriginalBallPosition(state.Pocket);
            uiBall.rectTransform.anchoredPosition = new Vector2(ball.x - 12, 12 - ball.y);
        }

        private readonly List<PromptKind> boardPrompts = new List<PromptKind>(4);
        private SBoxRouletteState boardPromptSnapshot;
        private int boardMaximumTotal;
        private uint boardCoinValue;
        private bool boardFooterPlaying;

        private void UpdateBoardPromptSchedule(SBoxRouletteState state)
        {
            var previous = boardPromptSnapshot;
            boardPromptSnapshot = state;
            if (state.Phase != SBoxRoulettePhase.Betting) return;
            if (previous == null || previous.Phase != state.Phase)
            {
                gameOverMessageLatched = true;
                ScheduleIdlePromptAt(System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.Frequency);
            }
            else if (state.TotalBet != previous.TotalBet)
            {
                RestartSourcePrompt(state.TotalBet > previous.TotalBet ? PromptKind.PressSpin :
                    state.Credit > 0 ? PromptKind.PlaceBets : PromptKind.InsertCredits);
            }
        }

        private void RenderBoardMessages(SBoxRouletteState state)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long frequency = System.Diagnostics.Stopwatch.Frequency;
            bool betting = state != null && state.Ready && state.Phase == SBoxRoulettePhase.Betting;
            bool result = state != null && state.Ready && state.Phase == SBoxRoulettePhase.Result;
            boardPrompts.Clear();
            if (betting && now >= promptReadyTimestamp)
            {
                if (gameOverMessageLatched) boardPrompts.Add(PromptKind.GameOver);
                if (state.AvailableCredits < boardChip || state.TotalBet > state.AvailableCredits) boardPrompts.Add(PromptKind.InsertCredits);
                if (state.TotalBet > 0 && state.TotalBet <= state.AvailableCredits && state.TotalBet <= boardMaximumTotal)
                    boardPrompts.Add(PromptKind.PressSpin);
                long next = (long)state.TotalBet + boardChip;
                if (next <= state.AvailableCredits && next <= boardMaximumTotal) boardPrompts.Add(PromptKind.PlaceBets);
            }
            RenderPromptFrames(boardPrompts, now, frequency, false);
            bool playFooter = betting || boardWheelPlaying || (result && state.BaseReturn == 0);
            if (playFooter != boardFooterPlaying)
            {
                if (playFooter) StartFooterMovieAt(now, frequency);
                else StopFooterMovieAt(now, frequency);
                boardFooterPlaying = playFooter;
            }
            if (playFooter || footerMoviePhase == FooterMoviePhase.Outro)
                RefreshFooterMovieUiAt(now, frequency);
            else uiFooterMovie.gameObject.SetActive(false);
        }

        private void RenderBoard()
        {
            if (boardPlayLabel == null) return;
            var state = BoardFresh ? board.State : null;
            var raycaster = portraitCanvas.GetComponent<GraphicRaycaster>();
            raycaster.enabled = state != null && state.Ready;
            bool allowInfo = BoardInfoAvailable && !boardAutoplay &&
                (state.Phase == SBoxRoulettePhase.Betting || state.Phase == SBoxRoulettePhase.Result ||
                 state.Phase == SBoxRoulettePhase.Settled);
            if (!allowInfo && (gameInfoOptionsOpen || paysPage >= 0))
            {
                CloseGameInfoOptions();
                if (paysPage >= 0) ClosePays();
            }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            TickGameInfoOptions(now);
            TickPaysTimeout(now);
            ServicePcPaysFlash();
            uiDenomTouch.interactable = BoardCanBet && state.CanSelectDenomination && !boardAutoplay;
            uiInfoButton.interactable = allowInfo && paysPage < 0;
            uiGameInfoSeePays.interactable = allowInfo && gameInfoOptionsOpen;
            uiGameInfoVolume.interactable = allowInfo && gameInfoOptionsOpen && !BallyPlayerVolumeDisabled();
            uiPaysExit.interactable = paysPage >= 0;
            int payProfile = state == null || state.Profile == 89 ? 0 : state.Profile == 93 ? 1 : 2;
            RefreshPlayerInfoPages(paysPage >= 0, allowInfo, payProfile);
            RenderBoardOutcome(state);
            RenderBoardMessages(state);
            RefreshHistoryUi();
            bool bet = BoardCanBet;
            bool table = bet || BoardResultTable;
            uiVoisinsButton.interactable = uiOrphelinsButton.interactable = uiTiersButton.interactable = table;
            uiNeighborButton.interactable = table && selectedNeighbor >= 0;
            bool spotInput = CanTouchBoardSpot && !boardAutoplay;
            if (boardSpotInput != spotInput)
            {
                boardSpotInput = spotInput;
                foreach (var button in uiBetButtons) button.interactable = spotInput;
                foreach (var frames in uiChipButtonStates) frames.GetComponent<Button>().interactable = spotInput;
            }
            uiUndoButton.interactable = bet && state.CanUndo;
            uiClearButton.interactable = bet && state.TotalBet > 0;
            uiSpinButton.interactable = BoardCanAct && (bet && (state.TotalBet > 0 || state.Rounds > 0) ||
                state.Phase == SBoxRoulettePhase.Result || state.Phase == SBoxRoulettePhase.Settled);
            bool showResult = state != null && !boardWheelPlaying && !uiFooterMovie.gameObject.activeSelf &&
                ((state.Phase == SBoxRoulettePhase.Result && state.UnpaidWin > 0) ||
                 (state.Phase == SBoxRoulettePhase.Settled && state.FinalReturn > 0));
            RenderBoardWinUi(state, showResult);
            boardPlayLabel.text = uiSpinButton.interactable && !showResult && !uiFooterMovie.gameObject.activeSelf ? (bet ? (state.TotalBet > 0 ? "SPIN" : "REBET") : "NEXT") : "";
            RenderBoardBonusUi(state);
            // BoardStatus belongs in the diagnostic log. Player prompts have their own renderer.
            uiFeedback.text = state == null ? "Waiting for board state" :
                SBoxIdea.NeedActivated() != 0 ? "SBox activation required (" + SBoxIdea.NeedActivated() + ")" : "";
            if (ReferenceEquals(displayedBoardState, state)) return;
            displayedBoardState = state;
            RenderBoardMeters(state);
            RefreshBoardStacks(state);
        }

        private long BoardDenominationCents(SBoxRouletteState state) => state.DenominationIndex > 0 ?
            SBoxRouletteState.DenominationCents[state.DenominationIndex - 1] : (long)boardCoinValue;

        private void RenderBoardMeters(SBoxRouletteState state)
        {
            long denomination = state == null ? 0 : BoardDenominationCents(state);
            bool showCurrency = state != null && state.Ready && denomination > 0;
            uiDenom.Set(denomination > 0 ? RouletteDenominationFormatter.ForFilmedCabinet(denomination) : "");
            uiCredit.Set(state == null ? "" : state.AvailableCredits.ToString());
            uiBet.Set(state == null ? "" : state.TotalBet.ToString());
            uiCashTitle.gameObject.SetActive(showCurrency && uiCashTitle.texture != null);
            uiCashBetBackground.gameObject.SetActive(showCurrency && uiCashBetBackground.texture != null);
            uiCashCredit.SetVisible(showCurrency);
            uiCashBet.SetVisible(showCurrency);
            uiCashCredit.Set(showCurrency ? RouletteDenominationFormatter.ForFeatureCurrency(state.AvailableCredits * denomination) : "");
            uiCashBet.Set(showCurrency ? RouletteDenominationFormatter.ForFeatureCurrency(state.TotalBet * denomination) : "");
        }

        private void SetBoardPaid(SBoxRouletteState state, uint amount, bool visible)
        {
            uiPaid.Set(visible ? amount.ToString() : "");
            long denomination = visible && state != null ? BoardDenominationCents(state) : 0;
            uiCashPaid.SetVisible(denomination > 0);
            uiCashPaidBackground.gameObject.SetActive(denomination > 0 && uiCashPaidBackground.texture != null);
            uiCashPaid.Set(denomination > 0 ? RouletteDenominationFormatter.ForFeatureCurrency(amount * denomination) : "");
        }

        private RawImage boardWinningSpot;
        private PictureLabel boardWinningSpotAmount;
        private SBoxRouletteState boardWinDetailsState;
        private List<WinningPayRecord> boardWinDetails;
        private RouletteProfile boardWinProfile;
        private OriginalResultCycleClock boardWinCycle;
        private bool boardWinAnimationPending;
        private long boardWinPresentationTimestamp = -1;
        private int boardWinRollDurationMs;
        private int boardWinSoundStep;
        private AudioClip boardWinTick;

        private bool BoardTakeWinOffered(SBoxRouletteState state) =>
            state != null && state.Ready && state.Phase == SBoxRoulettePhase.Result && state.UnpaidWin > 0 &&
            !boardAutoplay && !cabinetStarting && !boardWheelPlaying && !boardWinAnimationPending &&
            boardWinRollDurationMs == 0 && !uiFooterMovie.gameObject.activeSelf && !gameInfoOptionsOpen && paysPage < 0;

        private void CreateBoardWinUi()
        {
            var spotBounds = new Rect(0, 0, 119, 108);
            boardWinningSpot = UiImage(portraitRoot, spotBounds, betWinHighlight, "Board winning spot");
            boardWinningSpotAmount = new PictureLabel(boardWinningSpot.rectTransform, spotBounds,
                cyclePayFont, "Board spot payout", nativeSize: true);
            boardWinningSpot.gameObject.SetActive(false);

            const int sampleRate = 22050;
            var samples = new float[sampleRate / 22];
            for (int i = 0; i < samples.Length; ++i)
            {
                float envelope = Mathf.Sin(Mathf.PI * i / samples.Length);
                samples[i] = Mathf.Sin(2f * Mathf.PI * 880f * i / sampleRate) * envelope * .25f;
            }
            boardWinTick = AudioClip.Create("Payout step", samples.Length, 1, sampleRate, false);
            boardWinTick.SetData(samples, 0);
        }

        private void RenderBoardWinUi(SBoxRouletteState state, bool showResult)
        {
            bool result = state != null && state.Ready && state.Phase == SBoxRoulettePhase.Result;
            bool ordinaryWin = result && state.Wager > 0 && state.BaseReturn > 0 &&
                state.UnpaidWin == state.BaseReturn && state.DoubleRounds == 0;
            bool showingWin = ordinaryWin && showResult && !cabinetStarting;
            bool showingDetails = showingWin && !gameInfoOptionsOpen && paysPage < 0;
            if (!ordinaryWin)
            {
                boardWinPresentationTimestamp = -1;
                boardWinRollDurationMs = 0;
                boardWinAnimationPending = false;
                boardWinDetailsState = null;
                boardWinCycle = null;
            }
            if (!showingWin)
            {
                SetBoardWinCycleUi(0, null);
                SetBoardPaid(state, showResult ? (result ? state.UnpaidWin : state.FinalReturn) : 0, showResult);
                return;
            }

            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (boardWinPresentationTimestamp < 0)
            {
                boardWinPresentationTimestamp = now;
                bool animate = boardWinAnimationPending && !boardAutoplay;
                boardWinRollDurationMs = animate ? RackDurationMilliseconds[WinRackTier(state.UnpaidWin)] : 0;
                boardWinSoundStep = animate ? -1 : 5;
                boardWinAnimationPending = false;
                if (animate)
                    Debug.Log("ROULETTE_BOARD_RACK_START: paid=" + state.UnpaidWin + " durationMs=" + boardWinRollDurationMs);
            }
            long elapsedMs = OriginalRackClock.ElapsedMillisecondsLong(boardWinPresentationTimestamp,
                now, System.Diagnostics.Stopwatch.Frequency);
            if (boardWinRollDurationMs > 0 && (elapsedMs >= boardWinRollDurationMs || boardAutoplay))
            {
                Debug.Log("ROULETTE_BOARD_RACK_COMPLETE: paid=" + state.UnpaidWin +
                    " elapsedMs=" + elapsedMs + " autoplay=" + boardAutoplay);
                boardWinRollDurationMs = 0;
            }
            uint displayed = boardWinRollDurationMs == 0 ? state.UnpaidWin :
                (uint)((ulong)state.UnpaidWin * (ulong)elapsedMs / (uint)boardWinRollDurationMs);
            SetBoardPaid(state, displayed, true);
            int soundStep = boardWinRollDurationMs == 0 ? 5 : (int)(elapsedMs * 5 / boardWinRollDurationMs);
            if (soundStep > boardWinSoundStep)
            {
                boardWinSoundStep = soundStep;
                audioSource.PlayOneShot(boardWinTick, .3f);
            }
            if (!showingDetails)
            {
                SetBoardWinCycleUi(0, null);
                return;
            }

            if (!ReferenceEquals(boardWinDetailsState, state))
            {
                boardWinDetailsState = state;
                boardWinDetails = null;
                if (state.Bets.Count > 0 && state.TotalBet == state.Wager)
                {
                    var profile = RouletteProfile.Load(state.Profile.ToString());
                    var bets = state.Bets.ToDictionary(pair => pair.Key, pair => (long)pair.Value);
                    var detail = RouletteSession.EvaluateBaseSpin(profile, state.Pocket, bets, state.BetOrder, long.MaxValue);
                    if (detail.Returned == state.BaseReturn)
                    {
                        boardWinDetails = detail.WinningPays;
                        boardWinProfile = profile;
                    }
                }
            }
            int count = boardWinDetails == null ? 0 : boardWinDetails.Count;
            int recordCount = Math.Max(1, count);
            if (boardWinCycle == null || boardWinCycle.RecordCount != recordCount)
                boardWinCycle = new OriginalResultCycleClock(recordCount, 1500, now, System.Diagnostics.Stopwatch.Frequency);
            boardWinCycle.UpdateAt(now);
            var pay = count == 0 || !boardWinCycle.Visible ? null : boardWinDetails[boardWinCycle.VisibleIndex];
            SetBoardWinCycleUi(boardWinCycle.Visible ? state.UnpaidWin : 0, pay);
        }

        private void SetBoardWinCycleUi(uint total, WinningPayRecord pay)
        {
            SetTotalWinUi(total);
            uiLinePays.Set(pay == null ? "" :
                RoulettePayMessageFormatter.LinePays(boardWinProfile.Records[pay.BetId], pay.Amount));
            uiGamePays.Set(total > 0 ? "Game Pays " + total : "");
            boardWinningSpot.gameObject.SetActive(pay != null);
            if (pay == null) return;

            Vector2 center = originalLayout.bet_spots[pay.BetId - 100].ToRect().center;
            Vector2 halfSize = boardWinningSpot.rectTransform.rect.size * .5f;
            boardWinningSpot.rectTransform.anchoredPosition = new Vector2(center.x - halfSize.x, halfSize.y - center.y);
            boardWinningSpotAmount.Set(SourceBetSpotPayout(pay.Amount));
        }

        private void ShowBoardBetMarker(int spot)
        {
            if (spot < 0 || !CanTouchBoardSpot || !CanAffordBoardTouch()) { HideBetMarker(); return; }
            uint amount = VisibleBoardAmount(spot) + boardChip;
            Vector2 center = originalLayout.bet_spots[spot].ToRect().center;
            uiBetMarker.texture = originalPlacedChips[ClosestBetSelector(amount)];
            boardMarkerAmount.Set(amount.ToString());
            uiBetMarker.rectTransform.anchoredPosition = new Vector2(center.x - 36, 36 - center.y);
            uiBetMarker.gameObject.SetActive(true);
        }

        private sealed class BoardStack
        {
            public RawImage image;
            public PictureLabel label;
            public uint amount;
        }

        private readonly Dictionary<int, BoardStack> boardStacks = new Dictionary<int, BoardStack>();

        private void RefreshBoardStacks(SBoxRouletteState state)
        {
            foreach (var entry in boardStacks)
            {
                if ((state == null || !state.Bets.ContainsKey(entry.Key)) && !previewAmounts.ContainsKey(entry.Key - 100))
                    entry.Value.image.gameObject.SetActive(false);
            }
            if (state == null) return;
            foreach (var pair in state.Bets)
                DrawBoardStack(pair.Key - 100, VisibleBoardAmount(pair.Key - 100));
        }

        private void DrawBoardStack(int spot, uint amount)
        {
            BoardStack stack;
            if (!boardStacks.TryGetValue(100 + spot, out stack))
            {
                if (amount == 0) return;
                Vector2 c = originalLayout.bet_spots[spot].ToRect().center;
                stack = new BoardStack();
                stack.image = UiImage(betChipLayer, new Rect(c.x-36, c.y-36, 72, 72), null, "Placed chip " + (100 + spot));
                stack.label = new PictureLabel(stack.image.rectTransform, new Rect(21, 24, 30, 24),
                    chipStackFont, "Stack amount", nativeSize: true);
                boardStacks.Add(100 + spot, stack);
            }
            stack.image.gameObject.SetActive(amount != 0);
            if (amount == 0 || stack.amount == amount) return;
            stack.amount = amount;
            stack.image.texture = originalPlacedChips[ClosestBetSelector(amount)];
            stack.label.Set(amount.ToString());
        }
    }
}
#endif
