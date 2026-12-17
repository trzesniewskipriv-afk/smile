using SmileCharacter;
using SmileSurvival;
using UnityEngine;

namespace SmileWildlife
{
    /// <summary>Particle bugs that follow the player: fireflies glow at night, gnats buzz by day.</summary>
    [RequireComponent(typeof(ParticleSystem))]
    public class Fireflies : MonoBehaviour
    {
        public bool nightOnly = true;
        public bool dayOnly;
        public float followHeight = 1.2f;
        public float rate = 25f;

        ParticleSystem ps;
        Transform player;
        float nextPlayerSearch;

        void Awake() => ps = GetComponent<ParticleSystem>();

        void LateUpdate()
        {
            if (player == null)
            {
                if (Time.time >= nextPlayerSearch)
                {
                    nextPlayerSearch = Time.time + 1f;
                    player ??= FindAnyObjectByType<PlayerController>()?.transform;
                }
                if (player == null) return;
            }
            transform.position = player.position + Vector3.up * followHeight;
            var clock = SurvivalClock.Instance;
            bool night = clock != null && clock.IsNight;
            bool on = (!nightOnly || night) && (!dayOnly || !night);
            var em = ps.emission;
            em.rateOverTime = on ? rate : 0f;
        }
    }
}
