using System;
using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>Marker for anything publishable on the <see cref="EventBus"/>.</summary>
    public interface ISimulationEvent { }

    /// <summary>
    /// Typed publish/subscribe. Keeps "something happened" separate from "who cares" — the HUD,
    /// analytics, the Python bridge and other agents all observe the same stream without the
    /// producer knowing any of them exist.
    /// </summary>
    public sealed class EventBus
    {
        readonly Dictionary<Type, Delegate> _handlers = new Dictionary<Type, Delegate>();

        public void Subscribe<T>(Action<T> handler) where T : ISimulationEvent
        {
            if (handler == null) return;
            Type key = typeof(T);
            _handlers[key] = _handlers.TryGetValue(key, out Delegate existing)
                ? Delegate.Combine(existing, handler)
                : handler;
        }

        public void Unsubscribe<T>(Action<T> handler) where T : ISimulationEvent
        {
            if (handler == null) return;
            Type key = typeof(T);
            if (!_handlers.TryGetValue(key, out Delegate existing)) return;

            Delegate remaining = Delegate.Remove(existing, handler);
            if (remaining == null) _handlers.Remove(key);
            else _handlers[key] = remaining;
        }

        public void Publish<T>(T evt) where T : ISimulationEvent
        {
            if (!_handlers.TryGetValue(typeof(T), out Delegate existing)) return;
            if (existing is not Action<T> typed) return;

            // Invoke subscribers individually so a throwing subscriber cannot cancel the rest.
            Delegate[] list = typed.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try { ((Action<T>)list[i]).Invoke(evt); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        public void Clear() => _handlers.Clear();
    }
}
