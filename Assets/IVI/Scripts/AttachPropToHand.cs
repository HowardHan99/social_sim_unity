using System.Collections;
using UnityEngine;

namespace IVI
{
    /// <summary>
    /// Parents a prop to a humanoid body bone (hand, head, etc.) and applies a local pose.
    /// </summary>
    public class AttachPropToHand : MonoBehaviour
    {
        public enum AlignMode
        {
            Pivot = 0,
            BoundsTopToBone = 1,
            BoundsCenterToBone = 2,
            BoundsCenterToEyes = 3,
        }

        public Transform prop;
        public HumanBodyBones handBone = HumanBodyBones.RightHand;

        [Tooltip("Fallback bone name if GetBoneTransform fails (e.g. Bip01 R Hand, Bip01 Head).")]
        public string autoTagBoneName = "Bip01 R Hand";

        [Header("Local pose relative to the body bone")]
        public Vector3 localPosition = new Vector3(0.006f, 0.002f, 0.004f);
        public Vector3 localEulerAngles = new Vector3(-68f, 8f, 88f);
        public Vector3 localScale = new Vector3(4f, 4f, 4f);

        [Tooltip("On attach, derive local offsets from the prop's current scene pose.")]
        public bool captureOffsetFromCurrentPoseOnStart = false;

        [Tooltip("Apply Local Scale after parenting.")]
        public bool applyLocalScale = true;

        [Header("Snap a point of the prop onto the body")]
        [Tooltip("After parenting, slide the prop so a point of its mesh bounds lands on the bone (or eyes). " +
                 "Pivot = no adjustment. BoundsTopToBone = top of the prop sits at the bone (e.g. cane grip at hand). " +
                 "BoundsCenterToEyes = prop centered on the eyes (e.g. sunglasses).")]
        public AlignMode align = AlignMode.Pivot;

        [Tooltip("Extra nudge applied after aligning, in the body's own axes (x = right, y = up, " +
                 "z = forward). Negative x moves the prop to the person's left. Useful for fitting " +
                 "glasses higher or sideways on the face.")]
        public Vector3 alignOffset = Vector3.zero;

        [Header("Keep the prop level / upright (e.g. glasses)")]
        [Tooltip("Face the prop along the body's forward with world-up, so it stays horizontal " +
                 "regardless of the bone's or character's roll. Applied before alignment.")]
        public bool levelToBody = false;

        [Tooltip("Rotation correction (degrees) applied after leveling, to match how the mesh " +
                 "was authored (e.g. flip 180 on Y if it faces backwards).")]
        public Vector3 levelRotationOffset = Vector3.zero;

        [Header("Cane-style orientation (overrides Align when enabled)")]
        [Tooltip("Rotate the prop so its longest axis points forward and downward from the body, " +
                 "with the grip end sitting on the bone (e.g. a white cane held in the hand).")]
        public bool orientLongAxisForwardDown = false;

        [Tooltip("Angle of the far end below horizontal: 0 = straight ahead, 90 = straight down.")]
        [Range(0f, 90f)]
        public float forwardDownAngle = 50f;

        [Tooltip("Swap which end of the long axis is treated as the grip (attached to the bone). " +
                 "Enable this if the cane ends up pointing the wrong way.")]
        public bool flipGripEnd = false;

        [Header("Cane sweep while walking (cane-style orientation only)")]
        [Tooltip("Re-aim the cane every frame instead of letting it swing rigidly with the hand: grip on " +
                 "the hand, tip on the ground, sweeping side to side in step with the walk (two-point touch).")]
        public bool sweepWhileWalking = true;

        [Tooltip("Sweep half-angle in degrees to each side of the walking direction.")]
        [Range(0f, 45f)]
        public float sweepAmplitude = 22f;

        [Tooltip("Distance walked (m) for one full left-right-left sweep, i.e. one stride.")]
        public float sweepStrideLength = 1.3f;

        [Header("Debug (read-only)")]
        public bool debugAttached;
        public string debugAnchorTarget;

        Animator animator;
        Transform caneAnchor, caneMesh;
        Vector3 caneGripLocal, caneTipLocal, lastRootPosition;
        float sweepDistance, sweepWeight;

        void Start()
        {
            StartCoroutine(AttachWhenReady());
        }

        IEnumerator AttachWhenReady()
        {
            for (int i = 0; i < 90; i++)
            {
                if (TryAttach())
                    yield break;

                yield return null;
            }

            yield return new WaitForEndOfFrame();
            if (!TryAttach())
            {
                Debug.LogWarning(
                    $"[AttachPropToHand] Could not parent prop on '{name}'. " +
                    $"No animated {handBone} and no child named '{autoTagBoneName}'.",
                    this);
            }
        }

        bool TryAttach()
        {
            if (prop == null)
            {
                Debug.LogWarning("[AttachPropToHand] Prop is not assigned.", this);
                return false;
            }

            if (debugAttached)
                return true;

            animator = AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator != null && !animator.isInitialized && animator.runtimeAnimatorController != null)
                animator.Rebind();

            Transform anchor = ResolveAnchorTransform();
            if (anchor == null)
                return false;

            if (captureOffsetFromCurrentPoseOnStart)
                CaptureOffsetFromCurrentPose(anchor);

            prop.SetParent(anchor, false);
            prop.localPosition = localPosition;
            prop.localRotation = Quaternion.Euler(localEulerAngles);

            if (applyLocalScale)
                prop.localScale = localScale;

            if (levelToBody)
            {
                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
                prop.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(levelRotationOffset);
            }

            if (orientLongAxisForwardDown)
                OrientLongAxisForwardDown(anchor);
            else if (align != AlignMode.Pivot)
                AlignPropToBody(anchor);

            if (alignOffset != Vector3.zero)
                prop.position += transform.right * alignOffset.x
                               + transform.up * alignOffset.y
                               + transform.forward * alignOffset.z;

            debugAnchorTarget = anchor.name;
            debugAttached = true;
            return true;
        }

        // Slides the (already parented) prop so a chosen point of its mesh bounds
        // coincides with the bone (or the eyes). Because the prop is rigidly parented,
        // baking this offset once keeps it aligned as the body animates.
        void AlignPropToBody(Transform anchor)
        {
            // Use the mesh's own bounds moved into world space: Renderer.bounds is stale right after
            // reparenting (it is only refreshed at render time), which put the glasses beside the head.
            // Union over every part (glasses are frame + separate lenses), not just the first mesh.
            Bounds b = default;
            bool any = false;
            foreach (MeshFilter mf in prop.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null)
                    continue;
                Bounds lb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = mf.transform.TransformPoint(lb.center + Vector3.Scale(lb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (any) b.Encapsulate(p); else { b = new Bounds(p, Vector3.zero); any = true; }
                }
            }
            if (!any)
            {
                Renderer r = prop.GetComponentInChildren<Renderer>();
                if (r == null)
                    return;
                b = r.bounds;
            }

            Vector3 source;
            Vector3 target;
            switch (align)
            {
                case AlignMode.BoundsTopToBone:
                    source = new Vector3(b.center.x, b.max.y, b.center.z);
                    target = anchor.position;
                    break;
                case AlignMode.BoundsCenterToEyes:
                    source = b.center;
                    target = ResolveEyeTarget() ?? anchor.position;
                    break;
                default: // BoundsCenterToBone
                    source = b.center;
                    target = anchor.position;
                    break;
            }

            prop.position += target - source;
        }

        // Rotates the prop so its longest axis points forward and downward relative to the body,
        // then slides it so the grip end rests on the bone. Works off the mesh's longest dimension,
        // so it is independent of how the rig bone and the cane mesh were authored. Because the prop
        // is rigidly parented, this baked pose follows the hand as the body animates.
        void OrientLongAxisForwardDown(Transform anchor)
        {
            MeshFilter meshFilter = prop.GetComponentInChildren<MeshFilter>();
            Transform meshTransform = meshFilter != null ? meshFilter.transform : prop;

            Bounds localBounds;
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                localBounds = meshFilter.sharedMesh.bounds;
            }
            else
            {
                Renderer r = prop.GetComponentInChildren<Renderer>();
                if (r == null)
                    return;

                Vector3 c = meshTransform.InverseTransformPoint(r.bounds.center);
                Vector3 s = meshTransform.InverseTransformVector(r.bounds.size);
                localBounds = new Bounds(c, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
            }

            Vector3 size = localBounds.size;
            int axis = 0;
            if (size.y > size.x) axis = 1;
            if (size.z > size[axis]) axis = 2;

            Vector3 axisDir = Vector3.zero;
            axisDir[axis] = 1f;
            float half = size[axis] * 0.5f;
            Vector3 endALocal = localBounds.center - axisDir * half;
            Vector3 endBLocal = localBounds.center + axisDir * half;

            // Default: treat the higher end as the grip (canes are authored roughly upright).
            Vector3 endAWorld = meshTransform.TransformPoint(endALocal);
            Vector3 endBWorld = meshTransform.TransformPoint(endBLocal);
            bool aIsGrip = endAWorld.y >= endBWorld.y;
            if (flipGripEnd)
                aIsGrip = !aIsGrip;

            Vector3 gripLocal = aIsGrip ? endALocal : endBLocal;
            Vector3 tipLocal = aIsGrip ? endBLocal : endALocal;

            Vector3 currentDir = meshTransform.TransformPoint(tipLocal) - meshTransform.TransformPoint(gripLocal);
            if (currentDir.sqrMagnitude < 1e-6f)
                return;
            currentDir.Normalize();

            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude < 1e-4f ? Vector3.forward : forward.normalized;

            float a = forwardDownAngle * Mathf.Deg2Rad;
            Vector3 desiredDir = (forward * Mathf.Cos(a) + Vector3.down * Mathf.Sin(a)).normalized;

            prop.rotation = Quaternion.FromToRotation(currentDir, desiredDir) * prop.rotation;

            // Snap the grip end onto the bone after rotating.
            prop.position += anchor.position - meshTransform.TransformPoint(gripLocal);

            caneAnchor = anchor; caneMesh = meshTransform;
            caneGripLocal = gripLocal; caneTipLocal = tipLocal;
            lastRootPosition = transform.position;
        }

        void LateUpdate()
        {
            UpdateCaneSweep(Time.deltaTime);
        }

        // Runs after the Animator has posed the hand. Aims the cane from the grip to a tip point on
        // the ground ahead, swept left/right by distance walked; eases to centre when standing still.
        void UpdateCaneSweep(float dt)
        {
            if (!debugAttached || !orientLongAxisForwardDown || !sweepWhileWalking || caneAnchor == null || caneMesh == null)
                return;

            Vector3 delta = transform.position - lastRootPosition;
            lastRootPosition = transform.position;
            delta.y = 0f;
            float speed = dt > 1e-5f ? delta.magnitude / dt : 0f;
            sweepDistance += delta.magnitude;
            sweepWeight = Mathf.MoveTowards(sweepWeight, speed > 0.15f ? 1f : 0f, dt * 2f);

            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude < 1e-4f ? Vector3.forward : forward.normalized;
            float yaw = sweepAmplitude * sweepWeight * Mathf.Sin(2f * Mathf.PI * sweepDistance / Mathf.Max(0.1f, sweepStrideLength));
            Vector3 heading = Quaternion.AngleAxis(yaw, Vector3.up) * forward;

            Vector3 grip = caneMesh.TransformPoint(caneGripLocal);
            Vector3 currentDir = caneMesh.TransformPoint(caneTipLocal) - grip;
            float length = currentDir.magnitude;
            if (length < 1e-4f)
                return;

            // Pitch so the tip just reaches the ground under the character's root.
            float height = Mathf.Max(0.05f, caneAnchor.position.y - transform.position.y);
            float pitch = Mathf.Asin(Mathf.Clamp(height / length, Mathf.Sin(15f * Mathf.Deg2Rad), 1f));
            Vector3 desiredDir = heading * Mathf.Cos(pitch) + Vector3.down * Mathf.Sin(pitch);

            prop.rotation = Quaternion.FromToRotation(currentDir / length, desiredDir) * prop.rotation;
            prop.position += caneAnchor.position - caneMesh.TransformPoint(caneGripLocal);
        }

        Vector3? ResolveEyeTarget()
        {
            Transform leftEye = animator != null ? animator.GetBoneTransform(HumanBodyBones.LeftEye) : null;
            Transform rightEye = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightEye) : null;

            // Shared Rocketbox avatars don't map the eyes; the bones still exist in the hierarchy.
            if (leftEye == null || rightEye == null)
            {
                foreach (Transform t in transform.GetComponentsInChildren<Transform>(true))
                {
                    if (leftEye == null && t.name == "Bip01 LEye") leftEye = t;
                    else if (rightEye == null && t.name == "Bip01 REye") rightEye = t;
                }
            }

            if (leftEye != null && rightEye != null)
                return (leftEye.position + rightEye.position) * 0.5f;
            if (leftEye != null)
                return leftEye.position;
            if (rightEye != null)
                return rightEye.position;

            return null;
        }

        void CaptureOffsetFromCurrentPose(Transform anchor)
        {
            localPosition = anchor.InverseTransformPoint(prop.position);
            localEulerAngles = (Quaternion.Inverse(anchor.rotation) * prop.rotation).eulerAngles;

            if (applyLocalScale)
                localScale = prop.localScale;
        }

        Transform ResolveAnchorTransform()
        {
            if (animator != null)
            {
                Transform bone = animator.GetBoneTransform(handBone);
                if (bone != null)
                    return bone;
            }

            if (string.IsNullOrEmpty(autoTagBoneName))
                return null;

            foreach (Transform t in transform.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == autoTagBoneName)
                    return t;
            }

            return null;
        }
    }
}
