using System;
using System.IO;
using UnityEngine;
using UnityEngine.Events;

namespace SBoxApi
{
/// <summary>Attach beside the existing SBoxIOStream. Bind Button.onClick to these
/// methods and redraw exclusively from StateChanged. This component uses the
/// existing Android transport; it does not initialize a second connection.</summary>
public sealed class SBoxRouletteClient : MonoBehaviour
{
    [Tooltip("Stable identity of this physical board; do not reuse its store for another board.")]
    public string BoardIdentity = "";
    public int BetId = 100;
    public int ChipCredits = 1;
    public int NeighborPocket;
    public int SectorIndex;
    public bool SuitMode;
    public UnityEvent OnStateChanged = new UnityEvent();
    public UnityEvent OnCompleted = new UnityEvent();
    public UnityEvent OnFailure = new UnityEvent();
    public SBoxRouletteSession Session { get; private set; }
    public string LastError { get; private set; }
    public event Action<SBoxRouletteState> StateChanged;
    public event Action<int, SBoxRouletteState> Completed;

    private void OnEnable()
    {
        try
        {
            if (String.IsNullOrEmpty(BoardIdentity) ||
                BoardIdentity.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                BoardIdentity == "." || BoardIdentity == "..")
                throw new InvalidOperationException("Configure a stable physical BoardIdentity.");
            string path = Path.Combine(Application.persistentDataPath,
                                       "roulette-" + BoardIdentity + ".pending");
            Session = new SBoxRouletteSession(new SBoxRouletteFileStore(path));
            Session.StateChanged += StateReceived;
            Session.Completed += CommandCompleted;
            Session.Failure += Failed;
            Session.Refresh();
        }
        catch (Exception error)
        {
            Failed(error.Message);
        }
    }
    private void Update()
    {
        if (Session != null)
            Session.Tick(Time.unscaledDeltaTime);
    }
    private void OnDisable()
    {
        if (Session == null)
            return;
        Session.Dispose();
        Session = null;
    }
    private void StateReceived(SBoxRouletteState state)
    {
        OnStateChanged.Invoke();
        var handler = StateChanged;
        if (handler != null)
            handler(state);
    }
    private void CommandCompleted(int command, SBoxRouletteState state)
    {
        OnCompleted.Invoke();
        var handler = Completed;
        if (handler != null)
            handler(command, state);
    }
    private void Failed(string message)
    {
        LastError = message;
        Debug.LogError(message);
        OnFailure.Invoke();
    }
    private void Check(bool accepted)
    {
        if (!accepted)
            Failed("Roulette is busy or not ready; refresh board state.");
    }
    public void Refresh()
    {
        if (Session != null)
            Session.Refresh();
    }
    public void Bet()
    {
        if (Session != null && ChipCredits > 0)
            Check(Session.PlaceBet(BetId, (uint)ChipCredits));
    }
    public void Neighbors()
    {
        if (Session != null && ChipCredits > 0)
            Check(Session.Neighbors(NeighborPocket, (uint)ChipCredits));
    }
    public void Sector()
    {
        if (Session != null && ChipCredits > 0)
            Check(Session.Sector(SectorIndex, (uint)ChipCredits));
    }
    public void Undo()
    {
        if (Session != null)
            Check(Session.Undo());
    }
    public void Clear()
    {
        if (Session != null)
            Check(Session.Clear());
    }
    public void Repeat()
    {
        if (Session != null)
            Check(Session.Repeat());
    }
    public void Spin()
    {
        if (Session != null)
            Check(Session.Spin());
    }
    public void Double()
    {
        if (Session != null)
            Check(Session.StartDouble(SuitMode));
    }
    public void Red()
    {
        Guess(-1);
    }
    public void Black()
    {
        Guess(-2);
    }
    public void Heart()
    {
        Guess(0);
    }
    public void Diamond()
    {
        Guess(1);
    }
    public void Club()
    {
        Guess(2);
    }
    public void Spade()
    {
        Guess(3);
    }
    public void Guess(int choice)
    {
        if (Session != null)
            Check(Session.GuessDouble(choice));
    }
    public void Collect()
    {
        if (Session != null)
            Check(Session.Collect());
    }
    public void NextRound()
    {
        if (Session != null)
            Check(Session.NextRound());
    }
    public void RequestFeature(long balance, long target, int originalOption)
    {
        if (Session != null)
            Check(Session.RequestResidualCredit(balance, target, originalOption));
    }
    public void AcceptFeature()
    {
        if (Session != null)
            Check(Session.AcceptFeature());
    }
    public void CancelFeature()
    {
        if (Session != null)
            Check(Session.CancelFeature());
    }
    public void FeatureIntroDone()
    {
        if (Session != null)
            Check(Session.NotifyFeatureEvent(0x1b));
    }
    public void FeatureMovieDone()
    {
        if (Session != null)
            Check(Session.NotifyFeatureEvent(0x1c));
    }
    public void CompleteFeature()
    {
        if (Session != null)
            Check(Session.CompleteFeature());
    }
}
}
