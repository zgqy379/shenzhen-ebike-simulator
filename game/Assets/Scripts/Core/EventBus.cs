using System;
using System.Collections.Generic;

namespace SZDQ.Core
{
    /// <summary>
    /// 事件总线（M1 Phase 1 数据底座；技术架构设计 v0.2 §3）。
    ///
    /// 约定：
    ///   1. 事件是 struct：派发走 <c>in T</c>，不装箱；
    ///   2. 同步派发 Publish 不产生堆分配（订阅表在订阅时分配，不在派发时）；
    ///   3. 跨层通信用 Enqueue + Flush：入队在任意时刻发生，出队在固定步长阶段一次性清空。
    ///
    /// 每种事件一个泛型静态类（EventBus&lt;T&gt;），避免用字典做类型分派，也避免每帧分配。
    /// </summary>
    public static class EventBus<T> where T : struct
    {
        /// <summary>事件处理委托。用 in 传参，struct 事件不装箱。</summary>
        public delegate void Handler(in T evt);

        private static readonly List<Handler> _handlers = new List<Handler>();
        private static readonly Queue<T> _queued = new Queue<T>();

        /// <summary>订阅。重复订阅同一委托会被忽略。</summary>
        public static void Subscribe(Handler handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (!_handlers.Contains(handler)) _handlers.Add(handler);
        }

        /// <summary>退订。</summary>
        public static void Unsubscribe(Handler handler)
        {
            if (handler != null) _handlers.Remove(handler);
        }

        /// <summary>同步派发，立即调用所有订阅者。派发过程中订阅表变化不影响本次派发。</summary>
        public static void Publish(in T evt)
        {
            int count = _handlers.Count;
            for (int i = 0; i < count && i < _handlers.Count; i++) _handlers[i](evt);
        }

        /// <summary>入队，留到固定步长阶段 Flush 统一派发（跨层通信用）。</summary>
        public static void Enqueue(T evt)
        {
            _queued.Enqueue(evt);
        }

        /// <summary>清空队列并逐个派发，返回派发条数。</summary>
        public static int Flush()
        {
            int n = 0;
            while (_queued.Count > 0)
            {
                T evt = _queued.Dequeue();
                Publish(evt);
                n++;
            }
            return n;
        }

        /// <summary>队列里待派发的条数。</summary>
        public static int PendingCount
        {
            get { return _queued.Count; }
        }

        /// <summary>订阅者数量。</summary>
        public static int HandlerCount
        {
            get { return _handlers.Count; }
        }
    }
}
