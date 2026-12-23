using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Crew
{
    /// <summary>
    /// Keeps Crew's int object ids working on Unity 6.7+, where the InstanceID APIs are compile errors
    /// and objects are addressed by EntityId. Ints handed out here map back to their EntityId.
    /// </summary>
    public static class CrewIds
    {
#if UNITY_6000_7_OR_NEWER
        const string SessionKey = "Crew.Ids";
        // Each EntityId gets the next free int, so two objects never share an id
        // (folding the 64-bit EntityId into 32 bits collided).
        static readonly Dictionary<int, EntityId> s_ToEntity = new Dictionary<int, EntityId>();
        static readonly Dictionary<ulong, int> s_ToId = new Dictionary<ulong, int>();
        static int s_Next = 1;

        // Crew keeps ids in its state across domain reloads, as instance IDs used to survive them,
        // so the map does too. Like instance IDs, they last for one Editor session.
        static CrewIds()
        {
            foreach (var pair in SessionState.GetString(SessionKey, "").Split(';'))
            {
                var at = pair.IndexOf(':');
                if (at > 0 && int.TryParse(pair.Substring(0, at), out var id) && ulong.TryParse(pair.Substring(at + 1), out var raw))
                {
                    s_ToEntity[id] = EntityId.FromULong(raw);
                    s_ToId[raw] = id;
                }
            }
            AssemblyReloadEvents.beforeAssemblyReload += Save;
        }

        static void Save()
        {
            var sb = new System.Text.StringBuilder();
            lock (s_ToEntity)
                foreach (var kv in s_ToEntity)
                    sb.Append(kv.Key).Append(':').Append(EntityId.ToULong(kv.Value)).Append(';');
            SessionState.SetString(SessionKey, sb.ToString());
        }

        public static int Id(EntityId e)
        {
            if (e == EntityId.None) return 0;
            ulong raw = EntityId.ToULong(e);
            lock (s_ToEntity)
            {
                if (s_ToId.TryGetValue(raw, out var id)) return id;
                // Skip ids a saved map already uses.
                while (s_ToEntity.ContainsKey(s_Next)) s_Next++;
                id = s_Next++;
                s_ToId[raw] = id;
                s_ToEntity[id] = e;
                return id;
            }
        }

        public static EntityId ToEntity(int id)
        {
            lock (s_ToEntity) return s_ToEntity.TryGetValue(id, out var e) ? e : EntityId.None;
        }
        public static Object ToObject(int id) => id == 0 ? null : EditorUtility.EntityIdToObject(ToEntity(id));
        public static int CrewId(this Object o) => o is null ? 0 : Id(o.GetEntityId());
        public static int DirtyCount(int id) => EditorUtility.GetDirtyCount(ToEntity(id));

        public static int CrewInstanceId(this ChangeGameObjectStructureEventArgs a) => Id(a.entityId);
        public static int CrewInstanceId(this DestroyGameObjectHierarchyEventArgs a) => Id(a.entityId);
        public static int CrewInstanceId(this CreateGameObjectHierarchyEventArgs a) => Id(a.entityId);
        public static int CrewInstanceId(this ChangeGameObjectParentEventArgs a) => Id(a.entityId);
        public static int CrewInstanceId(this ChangeGameObjectOrComponentPropertiesEventArgs a) => Id(a.entityId);

        static readonly Dictionary<Action<int, Rect>, Action<EntityId, Rect>> s_Hooks = new Dictionary<Action<int, Rect>, Action<EntityId, Rect>>();

        public static void HookHierarchy(Action<int, Rect> handler)
        {
            if (s_Hooks.ContainsKey(handler)) return;
            Action<EntityId, Rect> wrapped = (e, r) => handler(Id(e), r);
            s_Hooks[handler] = wrapped;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += (e, r) => wrapped(e, r);
        }
#else
        public static Object ToObject(int id) => EditorUtility.InstanceIDToObject(id);
        public static int CrewId(this Object o) => o is null ? 0 : o.GetInstanceID();
        public static int DirtyCount(int id) => EditorUtility.GetDirtyCount(id);

        public static int CrewInstanceId(this ChangeGameObjectStructureEventArgs a) => a.instanceId;
        public static int CrewInstanceId(this DestroyGameObjectHierarchyEventArgs a) => a.instanceId;
        public static int CrewInstanceId(this CreateGameObjectHierarchyEventArgs a) => a.instanceId;
        public static int CrewInstanceId(this ChangeGameObjectParentEventArgs a) => a.instanceId;
        public static int CrewInstanceId(this ChangeGameObjectOrComponentPropertiesEventArgs a) => a.instanceId;

        public static void HookHierarchy(Action<int, Rect> handler)
        {
            EditorApplication.hierarchyWindowItemOnGUI += (id, r) => handler(id, r);
        }
#endif
    }
}
