using SBoxApi;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;

public class SBoxInit : MonoSingleton<SBoxInit>
{
    private const float Timeout = 10f;
    private bool started, waitingForReset;
    private int? resetResult;
    private string failure;

    public void Init(string matchIp, UnityAction onComplete = null)
    {
        if (started) return;
        started = true;
        SBoxModel.Instance.isSboxReady = false;
        SBoxModel.Instance.isSboxSandboxReady = false;
        MatchDebugManager.Instance.InitUdpNet(matchIp);
        if (!transform.TryGetComponent(out SBox sbox)) gameObject.AddComponent<SBox>();
        SBox.Init();
        if (!SBox.Initialized) { Fail("SBox communication initialization failed"); return; }
        StartCoroutine(WaitForHardware(onComplete));
    }

    private static bool IdeaReady()
    {
        return SBoxIdea.Ready() && Time.realtimeSinceStartup - SBoxIdea.LastStatusTime <= 3f;
    }

    private static bool SandboxReady()
    {
        return SBoxSandbox.Ready() && Time.realtimeSinceStartup - SBoxSandbox.LastStatusTime <= 3f;
    }

    private IEnumerator WaitForHardware(UnityAction onComplete)
    {
        // Both listeners are installed by SBox.Init. Accept either arrival order.
        float deadline = Time.realtimeSinceStartup + Timeout;
        while (!IdeaReady() || !SandboxReady())
        {
            if (Time.realtimeSinceStartup >= deadline)
            {
                Fail(!IdeaReady() ? "Waiting for IDEA 20001" : "Waiting for Sandbox 40001");
                yield break;
            }
            yield return null;
        }

        Debug.Log("SBOX_BOOT: 20001 and 40001 ready, requesting 40000");
        EventCenter.Instance.AddEventListener<int>(SBoxEventHandle.SBOX_SADNBOX_RESET, OnReset);
        waitingForReset = true;
        deadline = Time.realtimeSinceStartup + Timeout;
        if (!SBoxSandbox.TryStartupReset()) { Fail("Sandbox 40000 send failed"); yield break; }
        while (!resetResult.HasValue)
        {
            if (Time.realtimeSinceStartup >= deadline) { Fail("Sandbox 40000 timeout"); yield break; }
            yield return null;
        }
        StopWaiting();
        if (resetResult.Value != 0) { Fail("Sandbox 40000 status " + resetResult.Value); yield break; }
        if (!IdeaReady() || !SandboxReady()) { Fail("SBox disconnected during startup"); yield break; }

        // Preserve this roulette cabinet's existing fixed seat, independent of hardware ID.
        SBoxModel.Instance.macId = 1;
        SBoxModel.Instance.isSboxReady = true;
        SBoxModel.Instance.isSboxSandboxReady = true;
        SBoxSandboxListener.Instance.Init();
        Debug.Log("SBOX_BOOT: 40000 OK, reading real game configuration");
        onComplete?.Invoke();
    }

    private void OnReset(int result)
    {
        if (waitingForReset && !resetResult.HasValue) resetResult = result;
    }

    private void StopWaiting()
    {
        if (!waitingForReset) return;
        waitingForReset = false;
        EventCenter.Instance.RemoveEventListener<int>(SBoxEventHandle.SBOX_SADNBOX_RESET, OnReset);
    }

    private void Fail(string message)
    {
        StopWaiting();
        failure = message;
        Debug.LogError("SBOX_BOOT: " + message);
    }

    private void OnGUI()
    {
        if (failure == null) return;
        GUI.Box(new Rect(20, 20, Screen.width - 40, 80), failure +
            "\nCheck hardware and restart the application to retry.");
    }

    protected override void OnDestroy()
    {
        StopWaiting();
        base.OnDestroy();
    }
}
