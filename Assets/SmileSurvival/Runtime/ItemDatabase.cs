using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>All items and recipes. Lives in Resources/SmileSurvival so any script can reach it.</summary>
    [CreateAssetMenu(menuName = "Smile Survival/Item Database")]
    public class ItemDatabase : ScriptableObject
    {
        public List<ItemDef> items = new List<ItemDef>();
        public List<Recipe> recipes = new List<Recipe>();

        Dictionary<string, ItemDef> _lookup;
        int _builtFrom = -1;
        static ItemDatabase _instance;

        public static ItemDatabase Instance
        {
            get
            {
                if (_instance == null) _instance = Resources.Load<ItemDatabase>("SmileSurvival/ItemDatabase");
                return _instance;
            }
        }

        public ItemDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            // rebuild when the list size changes; compare with the list count we built from, not the dictionary size
            // (a duplicate or empty id would make those differ forever and rebuild the dictionary on every single lookup)
            if (_lookup == null || _builtFrom != items.Count)
            {
                _builtFrom = items.Count;
                _lookup = new Dictionary<string, ItemDef>(StringComparer.OrdinalIgnoreCase);
                foreach (var i in items) if (i != null && !string.IsNullOrEmpty(i.id)) _lookup[i.id] = i;
            }
            _lookup.TryGetValue(id, out var d);
            return d;
        }

        void OnValidate() => _lookup = null;
    }
}
