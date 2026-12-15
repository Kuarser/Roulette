#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Globalization;
using System.Linq;
using SBoxApi;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private const string ResidualAssets = "Original/ResidualCredit/";
        private RectTransform boardDoubleOffer, boardDoubleView, boardFeatureView;
        private Button[] boardColorChoices, boardSuitChoices;
        private Button boardTakeWin, boardAccept, boardCancel;
        private Text boardDoubleAmount, boardFeatureAmount;
        private RawImage boardDoubleFace, boardDoubleBackground, boardReel;
        private Texture2D[] boardWinFrames, boardLossFrames;
        private AudioClip boardSpinSound, boardTallySound;
        private string boardFeatureKey;
        private ulong featureMediaRevision;
        private float featureMediaElapsed;
        private int sentMediaEvent;
        private bool recoveredTally, mediaBlocked;

        [Serializable]
        private sealed class OfferTerms
        {
            public string revision;
            public uint balance, target;
            public int option;
        }
        private OfferTerms boardTerms;

        [UnityEngine.Scripting.Preserve]
        public void ReceiveAndroidResidualCredit(string message)
        {
            var fields=(message ?? "").Split(',');
            uint balance, target;
            int option;
            if (fields.Length != 3 || !uint.TryParse(fields[0], out balance) ||
                !uint.TryParse(fields[1], out target) || !int.TryParse(fields[2], out option) ||
                !RequestAndroidResidualCredit(balance,target,option))
                BoardStatus("Residual credit request declined; check terms and idle board state");
        }

        // Platform-owned RCG request. An ordinary denomination change never creates an offer.
        public bool RequestAndroidResidualCredit(uint balance, uint target, int originalOption)
        {
            if (!BoardCanBet || board.State.TotalBet != 0 || balance == 0 ||
                balance > board.State.Credit || target == 0 || originalOption < 4 || originalOption > 7 ||
                board.State.Revision >= ulong.MaxValue - 3) return false;
            boardTerms = new OfferTerms {
                revision = (board.State.Revision + 1).ToString(CultureInfo.InvariantCulture),
                balance = balance, target = target, option = originalOption
            };
            PlayerPrefs.SetString(boardFeatureKey, JsonUtility.ToJson(boardTerms));
            PlayerPrefs.Save();
            return board.RequestResidualCredit(balance, target, originalOption);
        }

        private Button BonusButton(RectTransform parent, Rect rect, string label, Action action,
            Texture2D art = null)
        {
            var button = UiButton(parent, rect, action, art);
            if (art == null)
            {
                button.targetGraphic.color = new Color(.12f,.09f,.09f,.97f);
                UiText((RectTransform)button.transform, new Rect(0,0,rect.width,rect.height),
                    label, 30, Color.white);
            }
            button.name = label;
            return button;
        }

        private void BuildBoardBonusUi()
        {
            boardDoubleOffer = UiRect(portraitRoot, new Rect(90, 856, 900, 95), "Board Double offer");
            BonusButton(boardDoubleOffer, new Rect(0,0,420,92), "Double: Red / Black",
                () => StartBoardDouble(false));
            BonusButton(boardDoubleOffer, new Rect(460,0,420,92), "Double: Suit",
                () => StartBoardDouble(true));

            boardDoubleView = UiRect(portraitRoot, new Rect(0,0,1080,1920), "Board Double");
            boardDoubleBackground = UiImage(boardDoubleView, new Rect(0,0,1080,1920),
                doubleBackground, "Double background");
            boardDoubleBackground.raycastTarget = true;
            boardDoubleFace = UiImage(boardDoubleView, new Rect(401,807,271,370), doubleCardback, "Card");
            boardDoubleAmount = UiText(boardDoubleView, new Rect(120,650,840,100), "", 38, Color.white);
            boardColorChoices = new[] {
                BonusButton(boardDoubleView,new Rect(60,892,310,193),"Red",()=>BoardGuess(-1),doubleRedButtonFlash),
                BonusButton(boardDoubleView,new Rect(707,892,310,193),"Black",()=>BoardGuess(-2),doubleBlackButton)
            };
            boardSuitChoices = new Button[4];
            int[] positions = {71,217,727,874};
            string[] labels = {"Heart","Diamond","Club","Spade"};
            for (int i=0; i<4; ++i)
            {
                int choice=i;
                boardSuitChoices[i]=BonusButton(boardDoubleView,new Rect(positions[i],1072,135,120),
                    labels[i],()=>BoardGuess(choice),suitButtons[i+2]);
            }
            boardTakeWin = BonusButton(boardDoubleView,new Rect(112,1331,142,60),"Take win",
                () => { if (BoardIn(SBoxRoulettePhase.Double)) board.Collect(); },doubleTakeWinButton);

            boardFeatureView = UiRect(portraitRoot,new Rect(0,0,1080,1920),"Board residual credit");
            FeatureArt(boardFeatureView, new Rect(0,0,1080,1920), "bBkgd").raycastTarget = true;
            FeatureArt(boardFeatureView, new Rect(440,1303,201,133), "bGambleToWin");
            boardReel = FeatureArt(boardFeatureView, new Rect(424,1492,249,174), "bReel");
            boardFeatureAmount = UiText(boardFeatureView,new Rect(280,1668,525,80),"",30,Color.white);
            boardAccept = FeatureButton(boardFeatureView,new Rect(380,1756,320,156),"Gamble","bSpinButton001",
                () => { if (BoardIn(SBoxRoulettePhase.FeatureOffer) && TermsMatch(board.State,0)) board.AcceptFeature(); });
            boardCancel = FeatureButton(boardFeatureView,new Rect(26,1740,222,50),"Cancel","bCancelButton001", CancelBoardOffer);
            boardSmallCancel = FeatureButton(boardFeatureView,new Rect(25,1810,104,50),"Cancel (small)","bCancelButtonSml001",CancelBoardOffer);
            boardHelp = FeatureButton(boardFeatureView,new Rect(26,1810,222,50),"Help","bHelpButton001",OpenBoardHelp);
            boardSmallHelp = FeatureButton(boardFeatureView,new Rect(144,1810,104,50),"Help (small)","bHelpButtonSmall001",OpenBoardHelp);
            boardAttendant = FeatureButton(boardFeatureView,new Rect(26,1740,222,50),"Attendant pay","bAttPayButton001",
                () => { if (BoardIn(SBoxRoulettePhase.FeatureOffer) && TermsMatch(board.State,0)) StartCabinetAction("FeatureHandpay",boardTerms.balance); });
            boardHelpPage = UiRect(boardFeatureView,new Rect(0,0,1080,1920),"RCG help");
            FeatureArt(boardHelpPage,new Rect(0,0,1080,1920),"bHelpBkgd").raycastTarget = true;
            FeatureArt(boardHelpPage,new Rect(440,1303,201,133),"bGTWtop");
            helpBoth = FeatureArt(boardHelpPage,new Rect(159,1721,763,48),"bAttPayCancel");
            helpCancel = FeatureArt(boardHelpPage,new Rect(293,1721,494,23),"bCancelOnly");
            helpAttendant = UiText(boardHelpPage,new Rect(159,1721,763,48),"Attendant Pay",26,Color.white);
            FeatureButton(boardHelpPage,new Rect(15,1857,126,29),"Exit help","bExitButton001",
                () => boardHelpPage.gameObject.SetActive(false));
            ResetBoardBonusUi();
        }

        private RectTransform boardHelpPage;
        private Button boardSmallCancel,boardHelp,boardSmallHelp,boardAttendant;
        private RawImage helpBoth,helpCancel;
        private Text helpAttendant;

        private RawImage FeatureArt(RectTransform parent,Rect rect,string name) =>
            UiImage(parent,rect,Resources.Load<Texture2D>(ResidualAssets+"bitmap/"+name),name);
        private Button FeatureButton(RectTransform parent,Rect rect,string name,string art,Action action) =>
            BonusButton(parent,rect,name,action,Resources.Load<Texture2D>(ResidualAssets+"bitmap/"+art));
        private void CancelBoardOffer()
        {
            if (BoardIn(SBoxRoulettePhase.FeatureOffer) && (board.State.FeatureKind==1 || board.State.FeatureKind==3))
                board.CancelFeature();
        }
        private void OpenBoardHelp()
        {
            if (!BoardIn(SBoxRoulettePhase.FeatureOffer)) return;
            int kind=board.State.FeatureKind;
            helpBoth.gameObject.SetActive(kind==1);
            helpAttendant.gameObject.SetActive(kind==2);
            helpCancel.gameObject.SetActive(kind==3);
            boardHelpPage.gameObject.SetActive(true);
        }

        private void ResetBoardBonusUi()
        {
            if (boardDoubleOffer) boardDoubleOffer.gameObject.SetActive(false);
            if (boardDoubleView) boardDoubleView.gameObject.SetActive(false);
            if (boardHelpPage) boardHelpPage.gameObject.SetActive(false);
            if (boardFeatureView) boardFeatureView.gameObject.SetActive(false);
            nextTallyRevision = 0;
            featureMediaRevision = 0;
            featureMediaElapsed = 0;
            sentMediaEvent = 0;
            recoveredTally = mediaBlocked = false;
            boardTerms = null;
        }

        private bool BoardIn(SBoxRoulettePhase phase) => BoardCanAct && board.State.Phase == phase;
        private void StartBoardDouble(bool suits)
        {
            if (BoardIn(SBoxRoulettePhase.Result) && BoardTakeWinOffered(board.State) && board.State.CanDouble)
                board.StartDouble(suits);
        }
        private void BoardGuess(int choice)
        {
            if (BoardIn(SBoxRoulettePhase.Double) && (choice < 0 || board.State.DoubleSuitMode))
                board.GuessDouble(choice);
        }
        private bool TermsMatch(SBoxRouletteState s, uint offset)
        {
            if (boardTerms == null && PlayerPrefs.HasKey(boardFeatureKey))
                boardTerms = JsonUtility.FromJson<OfferTerms>(PlayerPrefs.GetString(boardFeatureKey));
            ulong offer;
            return boardTerms != null && ulong.TryParse(boardTerms.revision,out offer) &&
                s.Revision >= offset && offer == s.Revision-offset && boardTerms.balance > 0 &&
                boardTerms.target > 0 && boardTerms.option == 8-s.FeatureKind;
        }

        private void RenderBoardBonusUi(SBoxRouletteState s)
        {
            if (!boardDoubleOffer) return;
            bool ready = s != null && s.Ready;
            bool offerDouble = BoardTakeWinOffered(s) && s.CanDouble;
            bool choosing = ready && s.Phase == SBoxRoulettePhase.Double;
            bool offer = ready && s.Phase == SBoxRoulettePhase.FeatureOffer;
            bool active = ready && s.Phase == SBoxRoulettePhase.FeatureActive;
            boardDoubleOffer.gameObject.SetActive(offerDouble && !ideckSecondDisplay);
            boardDoubleView.gameObject.SetActive(choosing);
            boardFeatureView.gameObject.SetActive(offer || active);
            if (!offer) boardHelpPage.gameObject.SetActive(false);
            if (choosing)
            {
                boardDoubleBackground.texture = s.DoubleSuitMode ? suitBackground : doubleBackground;
                boardDoubleFace.texture = s.DoubleRounds > 0 && s.Suit >= 0 ?
                    doubleSuitCards[OriginalDoubleSuit.ViewIndex(s.Suit)] :
                    (s.DoubleSuitMode ? suitCardback : doubleCardback);
                boardDoubleAmount.text = "Win " + s.UnpaidWin + "    Round " + (s.DoubleRounds+1);
                foreach (Button b in boardColorChoices) b.interactable = BoardCanAct;
                foreach (Button b in boardSuitChoices) b.gameObject.SetActive(s.DoubleSuitMode);
                boardTakeWin.interactable = BoardCanAct;
            }
            if (offer || active)
            {
                boardAccept.gameObject.SetActive(offer);
                boardCancel.gameObject.SetActive(offer && s.FeatureKind==3);
                boardSmallCancel.gameObject.SetActive(offer && s.FeatureKind==1);
                boardAttendant.gameObject.SetActive(offer && (s.FeatureKind==1 || s.FeatureKind==2));
                boardHelp.gameObject.SetActive(offer && s.FeatureKind!=1);
                boardSmallHelp.gameObject.SetActive(offer && s.FeatureKind==1);
                if (offer)
                {
                    bool known = TermsMatch(s,0);
                    boardAccept.interactable = known && BoardCanAct;
                    boardCancel.interactable = BoardCanAct;
                    boardReel.texture = Resources.Load<Texture2D>(ResidualAssets+"bitmap/bReel");
                    boardFeatureAmount.text = known ? "Gamble " + boardTerms.balance +
                        " credits for " + boardTerms.target : "Offer details unavailable";
                }
                else RenderActiveFeature(s);
            }
            else if (ready && s.Phase == SBoxRoulettePhase.Result && s.DoubleRounds > 0 && s.Suit >= 0)
            {
                string[] suits={"Heart","Diamond","Club","Spade"};
                boardMessage = "Double: " + suits[OriginalDoubleSuit.ViewIndex(s.Suit)] +
                    "    Win " + s.UnpaidWin + "    NEXT";
            }
        }

        private void BoardFeatureReceipt(int command,SBoxRouletteState s)
        {
            if (command != 20104 || sentMediaEvent == 0) return;
            // Protocol v2 omits the Active substage. If this installation has no offer
            // anchor, only an explicit rejection of IntroDone at the same revision
            // identifies a reel already acknowledged before restart.
            if (s.Status == -1 && sentMediaEvent == 0x1b && s.Revision == featureMediaRevision &&
                s.Phase == SBoxRoulettePhase.FeatureActive && !s.FeaturePrepared &&
                !TermsMatch(s,1))
            {
                recoveredTally = true;
                featureMediaElapsed = 0;
            }
            else if (s.Status == 0 && sentMediaEvent == 0x1b) nextTallyRevision = s.Revision;
            else if (s.Status != 0) mediaBlocked = true;
            sentMediaEvent = 0;
        }

        private void RenderActiveFeature(SBoxRouletteState s)
        {
            if (s.Revision != featureMediaRevision)
            {
                featureMediaRevision = s.Revision;
                featureMediaElapsed = 0;
                mediaBlocked = false;
                recoveredTally = false;
            }
            if (!BoardCanAct || sentMediaEvent != 0) return;
            if (mediaBlocked)
            {
                boardFeatureAmount.text = "Feature paused: " + boardMessage;
                return;
            }
            if (s.FeaturePrepared)
            {
                sentMediaEvent = 16;
                if (!board.CompleteFeature()) { sentMediaEvent=0; mediaBlocked=true; }
                return;
            }
            bool tally = recoveredTally || TermsMatch(s,2);
            // Without a local anchor, a successful IntroDone receipt supplies the tally revision.
            tally |= nextTallyRevision == s.Revision;
            if (boardWinFrames == null)
            {
                boardWinFrames = Resources.LoadAll<Texture2D>(ResidualAssets+"anim/aWin").OrderBy(x=>x.name).ToArray();
                boardLossFrames = Resources.LoadAll<Texture2D>(ResidualAssets+"anim/aNoWin").OrderBy(x=>x.name).ToArray();
                boardSpinSound = Resources.Load<AudioClip>(ResidualAssets+"sounds/GTW_Spin");
                boardTallySound = Resources.Load<AudioClip>(ResidualAssets+"sounds/credit_rack_2500_ms");
            }
            var frames = s.BaseReturn > 0 ? boardWinFrames : boardLossFrames;
            if (frames.Length == 0) { BoardStatus("Feature reel assets unavailable"); mediaBlocked=true; return; }
            if (featureMediaElapsed == 0) Play(tally ? boardTallySound : boardSpinSound);
            featureMediaElapsed += Time.unscaledDeltaTime;
            float duration = tally ? (boardTallySound ? boardTallySound.length : 2.5f) : frames.Length * .084f;
            boardReel.texture = tally ? frames[frames.Length-1] :
                frames[Mathf.Min(frames.Length-1,(int)(featureMediaElapsed/.084f))];
            long shown = tally ? (long)(s.BaseReturn * Math.Min(1.0, featureMediaElapsed/duration)) : 0;
            boardFeatureAmount.text = tally ? "Win " + shown : "Gamble " + s.Wager;
            if (featureMediaElapsed < duration) return;
            sentMediaEvent = tally ? 0x1c : 0x1b;
            if (!board.NotifyFeatureEvent(sentMediaEvent)) { sentMediaEvent=0; mediaBlocked=true; }
        }
        private ulong nextTallyRevision;
    }
}
#endif
