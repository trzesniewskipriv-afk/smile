using UnityEngine;

namespace SmileCharacter
{
    /// <summary>
    /// Sits on the Model (the GameObject with the Animator). Locomotion is code-driven, so root motion is ignored
    /// EXCEPT for states tagged "RootMotion" (vault, climb over the top, ladder exit, dodge, door...) and the
    /// traversal one-shots - those move Alex exactly as captured, so hands land on ledges and feet don't slide.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class AlexRootMotion : MonoBehaviour
    {
        public AlexTraversal traversal;
        Animator anim;

        void Awake()
        {
            anim = GetComponent<Animator>();
            if (traversal == null) traversal = GetComponentInParent<AlexTraversal>();
        }

        void OnAnimatorMove()
        {
            if (traversal != null) traversal.OnRootMotion(anim.deltaPosition, anim.deltaRotation);
        }
    }
}
