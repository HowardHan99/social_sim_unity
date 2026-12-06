using UnityEngine;

namespace SEAN.AutoTrial
{
    public static class CyclistGripIKHelper
    {
        public static bool HasHandlebar(GameObject avatar, string meshName = "Cylinder_Cylinder.001")
        {
            foreach (var mf in avatar.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.name == meshName) { return true; }
            }
            return false;
        }
    }

    /// <summary>
    /// Puts the cyclist's hands on the handlebar grips. The community Cyclist model's riding clip
    /// was authored for a different bike, so on this one the hands hang in front of and below the
    /// bar. Nothing in the prefab ever solved this (its two missing scripts were wheel spin and
    /// manual driving), so this pins both hands with Animator IK -- CyclistController's base layer
    /// already has the IK pass on.
    ///
    /// The grips are the two ends of the handlebar mesh's longest local axis, inset a little, read
    /// from mesh.bounds (no read/write access needed) and re-evaluated every frame through the bar's
    /// transform so they follow steering. Must sit on the rider's Animator GameObject.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class CyclistGripIK : MonoBehaviour
    {
        public string handlebarMeshName = "Cylinder_Cylinder.001";
        public float gripInsetMeters = 0.06f;
        [Range(0f, 1f)] public float weight = 1f;
        public float wristAboveBarMeters = 0.04f;
        public float fingerDropDeg = 30f;
        public float gripBelowTopMeters = 0.10f;

        private Animator animator;
        private Transform bar;
        // Grips are stored in the bar's local space (the bar geometry is rigid). Where the bar
        // ends up is not where the IK pass sees it, though: the bike's riding clip animates its
        // armature's positions AND rotations, and BikeAnimateInPlace restores only the positions,
        // in LateUpdate, after this pass. So the bar's final pose is rebuilt here from the chain's
        // initial local positions and current local rotations.
        private Vector3 gripA, gripB;
        private Transform[] chain;          // pinned armature root .. bar
        private Vector3[] chainLocalPos;
        private bool resolved;
        void Awake()
        {
            animator = GetComponent<Animator>();
        }

        // Before the first animation update, while the bike is still in its prefab pose.
        void Start()
        {
            if (!resolved) { Resolve(); }
        }

        private void Resolve()
        {
            resolved = true;
            Transform root = transform.parent != null ? transform.parent : transform;
            // The handlebar mesh is one of several parts under the steering bone, so take every
            // mesh under that bone and find its lateral extent in the rider's own frame (x = the
            // rider's right): the grips are the two lateral ends, inset, at the bar's height/depth.
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.name == handlebarMeshName) { bar = mf.transform.parent != null ? mf.transform.parent : mf.transform; break; }
            }
            if (bar != null)
            {
                // The steering bone also carries the fork and front wheel, so the grips come from
                // the single widest part (the bar itself): its lateral ends, at its own centre height.
                float minX = 0f, maxX = 0f, bestWidth = -1f;
                Vector3 mid = Vector3.zero;
                foreach (var mf in bar.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) { continue; }
                    Bounds b = mf.sharedMesh.bounds;
                    float lo = float.MaxValue, hi = float.MinValue, top = float.MinValue, topZ = 0f;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1));
                        Vector3 rp = transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                        float x = rp.x;
                        lo = Mathf.Min(lo, x); hi = Mathf.Max(hi, x);
                        if (rp.y > top) { top = rp.y; topZ = rp.z; }
                    }
                    if (hi - lo > bestWidth)
                    {
                        bestWidth = hi - lo; minX = lo; maxX = hi;
                        // That part also includes the stem: its centre sits below the bar and the top
                        // of its bounds above the grips. gripBelowTopMeters is calibrated on rendered
                        // frames of this one model (centre: wrists ~7 cm under the bar; top: ~12 cm over).
                        mid = new Vector3(0f, top - gripBelowTopMeters, topZ);
                    }
                }
                if (bestWidth < 0f) { bar = null; }
                else
                {
                    gripA = bar.InverseTransformPoint(transform.TransformPoint(new Vector3(minX + gripInsetMeters, mid.y, mid.z)));
                    gripB = bar.InverseTransformPoint(transform.TransformPoint(new Vector3(maxX - gripInsetMeters, mid.y, mid.z)));
                    var list = new System.Collections.Generic.List<Transform>();
                    for (Transform t = bar; t != null && t != root; t = t.parent)
                    {
                        list.Insert(0, t);
                        if (t.name == "Armature_sepeda") { break; }
                    }
                    chain = list.ToArray();
                    chainLocalPos = new Vector3[chain.Length];
                    for (int i = 0; i < chain.Length; i++) { chainLocalPos[i] = chain[i].localPosition; }
                    Debug.Log("[CyclistGripIK] bar width " + (maxX - minX).ToString("F3") + " m, grips at rider-local x="
                        + (minX + gripInsetMeters).ToString("F3") + "/" + (maxX - gripInsetMeters).ToString("F3")
                        + " y=" + mid.y.ToString("F3") + " z=" + mid.z.ToString("F3"));
                }
            }
            if (bar == null)
            {
                Debug.LogWarning("[CyclistGripIK] handlebar mesh '" + handlebarMeshName + "' not found under " + root.name);
            }
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (!resolved)
            {
                Resolve();
                Debug.Log("[CyclistGripIK] first IK pass on '" + name + "', handlebar " + (bar != null ? "found" : "missing"));
            }
            if (bar == null || animator == null || !animator.isHuman) { return; }
            Matrix4x4 m = chain[0].parent != null ? chain[0].parent.localToWorldMatrix : Matrix4x4.identity;
            for (int i = 0; i < chain.Length; i++)
            {
                m *= Matrix4x4.TRS(chainLocalPos[i], chain[i].localRotation, chain[i].localScale);
            }
            Vector3 a = m.MultiplyPoint3x4(gripA), b = m.MultiplyPoint3x4(gripB);
            // Left hand takes whichever grip lies on the rider's left.
            Vector3 right = transform.right;
            Vector3 left = Vector3.Dot(a - b, right) < 0f ? a : b;
            Vector3 rightGrip = left == a ? b : a;
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, weight);
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
            // The IK goal is the wrist: lift it to sit on top of the bar, and turn the hands from
            // their T-pose orientation (palm down, fingers pointing sideways) to fingers forward,
            // tipped down over the bar.
            Vector3 lift = transform.up * wristAboveBarMeters;
            animator.SetIKPosition(AvatarIKGoal.LeftHand, left + lift);
            animator.SetIKPosition(AvatarIKGoal.RightHand, rightGrip + lift);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, weight);
            animator.SetIKRotationWeight(AvatarIKGoal.RightHand, weight);
            animator.SetIKRotation(AvatarIKGoal.LeftHand, transform.rotation * Quaternion.Euler(0f, 90f, -fingerDropDeg));
            animator.SetIKRotation(AvatarIKGoal.RightHand, transform.rotation * Quaternion.Euler(0f, -90f, fingerDropDeg));
        }
    }
}
