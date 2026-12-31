/**
 * @file    
 * @author  Huang Wen <Email:ww1383@163.com, QQ:214890094, WeChat:w18926268887>
 * @version 1.0
 *
 * @section LICENSE
 *
 * Permission is hereby granted, free of charge, to any person obtaining a
 * copy of this software and associated documentation files (the "Software"),
 * to deal in the Software without restriction, including without limitation
 * the rights to use, copy, modify, merge, publish, distribute, sublicense,
 * and/or sell copies of the Software, and to permit persons to whom the
 * Software is furnished to do so, subject to the following conditions:
 * 
 * The above copyright notice and this permission notice shall be included
 * in all copies or substantial portions of the Software.
 *
 * @section DESCRIPTION
 *
 * This file is ...
 */
using Newtonsoft.Json;
using System.Collections.Generic;
using UnityEngine;

namespace Hal
{
    public static class SBoxIOEvent
    {
        public delegate void EventCallback(SBoxPacket packet);
        static Dictionary<int, EventCallback> EventDictionary = new Dictionary<int, EventCallback>();

        /**
          *  @brief          锟斤拷锟斤拷锟铰硷拷锟截碉拷锟斤拷只锟杰硷拷一锟斤拷EventId锟侥回碉拷锟斤拷锟截革拷锟侥加诧拷锟斤拷去
          *  @param[in]      EventId 锟铰硷拷ID
          *  @param[in]      Callback 锟铰硷拷锟截碉拷
          *  @return         锟斤拷
          *  @details        
          */
        /**
          *  @brief          尝试注册事件回调，已被占用则返回 false
          *  @param[in]      eventId 事件ID
          *  @param[in]      callback 事件回调
          *  @return         注册成功返回 true
          *  @details        与 AddListener 不同：不静默丢弃冲突，由调用方判断
          */
        public static bool TryAddListener(int eventId, EventCallback callback)
        {
            if (callback == null || EventDictionary.ContainsKey(eventId)) return false;
            EventDictionary.Add(eventId, callback);
            return true;
        }

        /**
          *  @brief          仅当当前回调就是传入回调时才移除
          *  @param[in]      eventId 事件ID
          *  @param[in]      callback 事件回调
          *  @return         无
          *  @details        避免误删后来者注册的同 ID 回调
          */
        public static void RemoveListener(int eventId, EventCallback callback)
        {
            EventCallback current;
            if (EventDictionary.TryGetValue(eventId, out current) && current == callback)
                EventDictionary.Remove(eventId);
        }
        public static void AddListener(int EventId, EventCallback Callback)
        {
            if (EventId == 20053)
            {
                Debug.LogWarning($"[OutStateDebug] AddListener(20053) 琚皟鐢? 璇?EventId 宸插瓨鍦?{EventDictionary.ContainsKey(EventId)}, 宸插瓨鍦ㄥ垯鏈娉ㄥ唽灏嗚闈欓粯涓㈠純");
            }
            if (EventDictionary.ContainsKey(EventId))
            {

            }
            else
            {
                EventDictionary.Add(EventId, Callback);
            }
        }

        /**
          *  @brief          删锟斤拷锟铰硷拷锟截碉拷
          *  @param[in]      EventId 锟铰硷拷ID
          *  @return         锟斤拷
          *  @details        
          */
        public static void RemoveListener(int EventId)
        {
            if (EventDictionary.ContainsKey(EventId))
            {
                EventDictionary.Remove(EventId);
            }
        }

        /**
          *  @brief          锟斤拷锟斤拷锟铰硷拷
          *  @param[in]      EventId 锟铰硷拷ID
          *  @param[in]      packet 锟铰硷拷锟截碉拷锟侥诧拷锟斤拷
          *  @return         锟斤拷
          *  @details        
          */
#if SBOX_COMMAND_LAB
        public static System.Action<SBoxPacket> PacketObserver;
#endif
        public static void SendEvent(int EventId, SBoxPacket packet)
        {
#if SBOX_COMMAND_LAB
            var labObserver = PacketObserver;
            if (labObserver != null)
            {
                try { labObserver(packet); }
                catch (System.Exception e) { Debug.LogWarning("SBOX_LAB_OBSERVER_ERROR: " + e); }
            }
#endif
            if (packet != null && SBoxIOStream.RouteRead(packet)) return;
            EventCallback Callback;
            //if (EventId != 20001
            //    && EventId != 20021
            //    && EventId != 20040
            //    && EventId != 20053
            //    && EventId != 40001)
            //    Debug.LogWarning($"<color=#FF8000>{EventId} SBoxPacket:{JsonConvert.SerializeObject(packet)}</color>");
            if (EventDictionary.TryGetValue(EventId, out Callback))
            {
                Callback(packet);
            }
        }
    }
}

