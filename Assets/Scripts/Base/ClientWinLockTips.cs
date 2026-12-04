using GameUtil;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

public class ClientWinLockTips : MonoSingleton<ClientWinLockTips>
{
    private Text text;
    private float showTime;
    private bool isShow = true;
    private DelayTimer showTimer;
    private RectTransform rect;

    private void Awake()
    {
        //单例,初始化需要挂载物体显示,所以显示着但是scale=0
        //如果报错,问题链接指向这里,去看一下是否是隐藏了物体
        text = transform.Find("Text").GetComponent<Text>();
        rect = transform.GetComponent<RectTransform>();
    }

    public void ChangeTips(string str)
    {
        text.text = str;
    }

    public void ShowTips(string str, float time = 3)
    {
        if (text.text == str && isShow) return;
        rect.anchoredPosition = Vector3.zero;
        Show(str, time, false);
    }

    public void ShowSystemTips(string str, float time = 3)
    {
        if (text.text == str && isShow) return;
        //副屏台面已旋转 90° 正视，提示按原横屏比例换算后写死：
        //原 (0,260) 相对 1920x1080，旋转后按 1080x1920 还原为 462，再随台面同向转为 (-462,0)
        rect.anchoredPosition = new Vector2(-462, 0);
        Show(str, time, true);
        // TipsStruct tipsStruct = new TipsStruct //发了两次
        // {
        //     str = str,
        //     time = time
        // };
        // MsgInfo msg = new MsgInfo
        // {
        //     cmd = (int)S2C_CMD.S2C_ShowClientWinLock,
        //     id = -1,
        //     jsonData = JsonConvert.SerializeObject(tipsStruct)
        // };
        // NetMgr.Instance.SendToAllClient(JsonConvert.SerializeObject(msg));
    }

    private void Show(string str, float time = 3, bool isSystem = false)
    {
        text.text = str;
        showTime = time;
        if (showTime > -1)
        {
            isShow = true;
            ShowTimer(time);
        }
        else
            isShow = true;
        transform.localScale = isSystem ? Vector3.one * 0.85f : Vector3.one;
        // 副屏台面绕 Z 旋转 90° 正视，提示朝向跟随台面，避免竖装后文字横躺
        transform.localEulerAngles = new Vector3(0, 0, 90);
    }

    private void ShowTimer(float time)
    {
        if (showTimer == null)
            showTimer = Timer.DelayAction(time, HideTips);
        else
            showTimer.Restart();
    }

    public void HideTips()
    {
        if (showTimer != null)
            showTimer.Cancel();
        text.text = "";
        transform.localScale = Vector3.zero;
        isShow = false;
        // NetMgr.Instance.SendToAllClient(JsonConvert.SerializeObject(new MsgInfo
        // {
        //     cmd = (int)S2C_CMD.S2C_HideClientWinLock,
        //     id = -1,
        // }));
    }
}
