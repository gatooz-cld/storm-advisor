using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace StormAdvisor
{
    /// <summary>Demande au jeu quel élément d'interface est au premier plan à un endroit de l'écran (lecture seule, aucun clic envoyé).</summary>
    static class Pointer
    {
        static bool ready, broken; static string error;
        static PropertyInfo current, position, target; static MethodInfo raycast; static Type pointerType; static IList hits;

        static void Init()
        {
            ready = true;
            var es = Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI", true);
            pointerType = es.Assembly.GetType("UnityEngine.EventSystems.PointerEventData", true);
            var result = es.Assembly.GetType("UnityEngine.EventSystems.RaycastResult", true);
            hits = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(result));
            current = es.GetProperty("current"); position = pointerType.GetProperty("position"); target = result.GetProperty("gameObject");
            raycast = es.GetMethod("RaycastAll", new[] { pointerType, hits.GetType() });
            if (current == null || position == null || target == null || raycast == null) throw new MissingMemberException("EventSystem");
        }

        /// <summary>Élément au premier plan sous chaque point (coordonnées écran, y vers le bas) ; null là où il n'y a rien.</summary>
        public static List<GameObject> Top(IEnumerable<Vector2> points)
        {
            var l = new List<GameObject>(); if (broken) return l;
            try
            {
                if (!ready) Init();
                var es = current.GetValue(null, null); if (es == null || es.Equals(null)) return l;
                var data = Activator.CreateInstance(pointerType, es);
                foreach (var p in points)
                {
                    hits.Clear(); position.SetValue(data, new Vector2(p.x, Screen.height - p.y), null);
                    raycast.Invoke(es, new[] { data, hits });
                    l.Add(hits.Count > 0 ? target.GetValue(hits[0], null) as GameObject : null);
                }
            }
            catch (Exception e) { broken = true; error = (e.InnerException ?? e).Message; l.Clear(); }   // le mod se comporte alors comme avant
            finally { if (hits != null) hits.Clear(); }
            return l;
        }
        public static string State { get { return broken ? "indisponible : " + error : ready ? "ok" : "pas encore utilisé"; } }
    }
}
