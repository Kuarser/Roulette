using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using static UsbTouchDataParser;

public class MyTriggerDetection : MonoBehaviour
{
    private RectTransform rect;

    private float checkTimer;
    private bool hadEnter;
    //额,不知道怎么给别人用,就写到model 单例里面去了
    //private bool canEnter;//现在能压住吗?如果是其他界面在上方,就不能压住;如果是当前界面在上方,就能压住

    public UnityAction pointerEnter;
    public UnityAction pointerExit;

    private void Awake()
    {
        //canEnter = true;
        hadEnter = false;
        rect = GetComponent<RectTransform>();
    }

    private void Update()
    {
        checkTimer += Time.deltaTime;
        if (checkTimer >= ScreenModel.CheckInternal)
        {
            checkTimer = 0;
            if (Model.Instance.myTriggerDetectionCanEnterCount != 0)
            {
                //Debug.Log($"Model.Instance.myTriggerDetectionCanEnterCount:{Model.Instance.myTriggerDetectionCanEnterCount}");
                if (hadEnter)
                    ExecutePointerExit();
                return;
            }
            //Model.Instance.myTriggerDetectionCanEnterCount = 0;
            // 原实现写死读 display1 字典与 displayCameraDic[1]；改为按字典遍历，
            // 哪块屏有触摸点就检查哪块屏（触发检测只用于通用 UI，不绑定具体屏号）。
            bool isIn = false;
            // 遍历所有屏幕的触摸点（原实现写死 display1 字典与 displayCameraDic[1]）。
            // 触发检测服务于通用 UI，不绑定具体屏号；有相机配置的屏才参与命中判定。
            foreach (KeyValuePair<int, Dictionary<int, TouchPoint>> screen in ScreenModel.Instance.touchPointDics)
            {
                int display = screen.Key;
                Camera uiCamera;
                if (ScreenModel.Instance.displayCameraDic == null ||
                    !ScreenModel.Instance.displayCameraDic.TryGetValue(display, out uiCamera) || uiCamera == null)
                    continue;
                foreach (TouchPoint touchPoint in screen.Value.Values)
                {
                    if (touchPoint.phase == TouchPhase.Canceled) continue;
                    if (IsScreenPointInUI(rect, touchPoint.pos, uiCamera) && touchPoint.phase != TouchPhase.Ended)
                    {
                        isIn = true;
                        break;
                    }
                }
                if (isIn) break;
            }
            if (isIn)
                ExecutePointerEnter();
            else
                ExecutePointerExit();
        }
    }

    public void ExecutePointerEnter()
    {
        if (pointerEnter != null && !hadEnter)
        {
            //Debug.Log("能执行?");
            pointerEnter?.Invoke();
            hadEnter = true;
        }
    }

    public void ExcutePointerClick()
    {

    }

    public void ExecutePointerPressing()
    {

    }

    public void ExecutePointerLongPress()
    {

    }

    public void ExecutePointerExit()
    {
        if (pointerExit != null && hadEnter)
        {
            pointerExit?.Invoke();
            hadEnter = false;
        }
    }

    /// <summary>
    /// 判断屏幕坐标点是否在指定 RectTransform 内
    /// </summary>
    public bool IsScreenPointInUI(RectTransform rectTransform, Vector2 screenPoint, Camera uiCamera = null)
    {
        return RectTransformUtility.RectangleContainsScreenPoint(rectTransform, screenPoint, uiCamera);
    }

    //public void SetCanEnter(bool can)
    //{
    //    canEnter = can;
    //}
}
