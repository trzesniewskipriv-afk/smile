using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// Which blueprint recipes Alex knows (ported from NorthKit's RecipeBook + unlock conditions).
    /// Recipes with needsBlueprint stay hidden until a blueprint item that teaches them is read.
    /// </summary>
    public class RecipeBook : MonoBehaviour
    {
        public static RecipeBook Instance { get; private set; }
        public readonly HashSet<string> known = new HashSet<string>();
        public event Action<string> Learned;

        void Awake() => Instance = this;

        public bool Knows(Recipe r) => r == null || !r.needsBlueprint || known.Contains(r.id);

        public bool Learn(string recipeId)
        {
            if (string.IsNullOrEmpty(recipeId) || !known.Add(recipeId)) return false;
            Learned?.Invoke(recipeId);
            return true;
        }

        /// <summary>Reads a blueprint item. Returns the names learned (empty = already knew all).</summary>
        public List<string> Read(ItemDef d)
        {
            var got = new List<string>();
            if (d == null || string.IsNullOrEmpty(d.teachesRecipe)) return got;
            foreach (var id in d.teachesRecipe.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                if (Learn(id)) got.Add(ItemDatabase.Instance?.recipes.FirstOrDefault(r => r.id == id)?.displayName ?? id);
            return got;
        }
    }
}
