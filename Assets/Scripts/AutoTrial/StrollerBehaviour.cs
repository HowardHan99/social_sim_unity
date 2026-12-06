using System.Collections;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Type unit test (--stroller): the pedestrian pushes a baby stroller (pram). The stroller
    /// (Resources/Props/Stroller, built from primitives in Blender; its push bar is the child
    /// "Handle") rolls on the ground ahead of the pedestrian with the push bar at arm's length,
    /// and both hands grip the bar, posed with ReactionGesturePose's two-bone IK after the Animator
    /// each frame. Legs, hips and spine keep the walk cycle, as with PhoneBehaviour.
    /// </summary>
    [DefaultExecutionOrder(10002)]
    public class StrollerBehaviour : MonoBehaviour
    {
        private const string StrollerResource = "Props/Stroller";

        // Push bar ahead of the pelvis, and the hands' spacing along it.
        public float reach = 0.45f;
        public float gripHalfWidth = 0.19f;

        private Animator animator;
        private Transform stroller;
        private Transform handle;
        private Quaternion modelToForward;
        private Vector3 handleLocal;
        private bool ready, loggedHips;

        private IEnumerator Start()
        {
            yield return null;
            yield return null;
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                Debug.LogError("[Stroller] no humanoid animator on '" + name + "'");
                yield break;
            }
            if (!animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            var asset = Resources.Load<GameObject>(StrollerResource);
            if (asset == null) { Debug.LogError("[Stroller] missing Resources/" + StrollerResource); yield break; }

            stroller = Instantiate(asset).transform;
            stroller.name = "Stroller";
            foreach (var c in stroller.GetComponentsInChildren<Collider>(true)) { Destroy(c); }
            stroller.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            handle = stroller.Find("Handle");
            var body = stroller.Find("Stroller");
            if (handle == null || body == null) { Debug.LogError("[Stroller] model lacks Handle/Stroller parts"); yield break; }
            // The model's own forward: from the push bar toward the body, on the ground plane.
            Vector3 handleCentre = handle.GetComponent<Renderer>().bounds.center;
            Vector3 fwd = body.GetComponent<Renderer>().bounds.center - handleCentre;
            fwd.y = 0f;
            modelToForward = Quaternion.Inverse(Quaternion.LookRotation(fwd.normalized, Vector3.up));
            handleLocal = handleCentre;
            ready = true;
            Debug.Log("[Stroller] pushing a stroller: '" + name + "', push bar at " + handleCentre.y.ToString("F2") + " m");
        }

        void LateUpdate()
        {
            if (!ready) { return; }
            Vector3 f = transform.forward;
            f.y = 0f;
            f.Normalize();
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            if (!loggedHips)
            {
                loggedHips = true;
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Debug.Log("[Stroller] hips in root frame " + transform.InverseTransformPoint(hips.position).ToString("F3")
                    + " handleLocal " + handleLocal.ToString("F3"));
            }

            // Wheels on the ground, push bar reach ahead of the walker's root (the hips sway).
            Quaternion rot = Quaternion.LookRotation(f, u) * modelToForward;
            Vector3 bar = new Vector3(transform.position.x, 0f, transform.position.z) + f * reach;
            Vector3 handleOffset = rot * handleLocal;
            stroller.SetPositionAndRotation(
                new Vector3(bar.x - handleOffset.x, transform.position.y, bar.z - handleOffset.z), rot);
            Vector3 grip = handle.GetComponent<Renderer>().bounds.center;

            for (int side = 0; side < 2; side++)
            {
                bool right = side == 0;
                Vector3 out_ = right ? r : -r;
                // Overhand grip: wrist just behind and above the bar, fingers forward and down over it.
                Vector3 wrist = grip + out_ * gripHalfWidth - f * 0.07f + u * 0.03f;
                Vector3 finger = (f - u * 0.5f).normalized;
                Vector3 palm = (-u + f * 0.2f).normalized;
                ReactionGesturePose.Arm(animator, right, wrist, finger, palm, (-u + out_ * 0.5f - f * 0.3f).normalized, 1f);
                ReactionGesturePose.CurlFingers(animator, right, palm, 60f);
            }
        }

        void OnDestroy()
        {
            if (stroller != null) { Destroy(stroller.gameObject); }
        }
    }
}
