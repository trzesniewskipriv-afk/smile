using UnityEngine;

namespace SmileStory
{
    /// <summary>Which idle the story character plays while standing around.</summary>
    public enum StoryNpcPose
    {
        Idle = 0,
        LookAround = 1,
        WarmHands = 2,
        Sit = 3,
        Injured = 4,
        Workbench = 5,
    }

    /// <summary>
    /// Marks a main-story human (quest giver, villain, helper). Holds who they are in the story
    /// and picks their idle in the shared StoryNpc animator. Rumours, quests and dialogue will
    /// hang off this later; for now they just stand there looking important.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StoryNpc : MonoBehaviour
    {
        private static readonly int PoseId = Animator.StringToHash("Pose");

        [SerializeField] private string _displayName = "Stranger";
        [SerializeField, TextArea(2, 4)] private string _storyRole = "";
        [SerializeField] private StoryNpcPose _pose = StoryNpcPose.Idle;
        [Tooltip("Start each character at a random point of its idle, so a group doesn't breathe in sync like a boy band.")]
        [SerializeField] private bool _randomStartTime = true;

        private Animator _animator;

        public string DisplayName => _displayName;
        public string StoryRole => _storyRole;

        public StoryNpcPose Pose
        {
            get => _pose;
            set { _pose = value; Apply(); }
        }

        private void Awake()
        {
            _animator = GetComponentInChildren<Animator>();
        }

        private void OnEnable()
        {
            Apply();
            if (_randomStartTime && _animator != null && _animator.runtimeAnimatorController != null)
                _animator.Play(0, 0, Random.value);
        }

        private void OnValidate()
        {
            if (Application.isPlaying) Apply();
        }

        private void Apply()
        {
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_animator == null || _animator.runtimeAnimatorController == null) return;
            _animator.SetInteger(PoseId, (int)_pose);
        }
    }
}
