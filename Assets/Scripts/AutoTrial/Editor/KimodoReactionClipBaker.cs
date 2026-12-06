using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Bakes a Kimodo SOMA BVH (exported with --bvh_standard_tpose) straight into a Humanoid
    /// muscle-curve AnimationClip asset, with no Blender/FBX step: the BVH skeleton is built in a
    /// preview scene, given a Humanoid avatar from its T-pose rest offsets (the S83 explicit SOMA
    /// bone map -- the LeftLeg=thigh / LeftShin=calf / Spine2=Chest traps apply here too), and every
    /// frame is read back through HumanPoseHandler into RootT/RootQ + muscle curves. The result
    /// retargets onto any Humanoid pedestrian like an imported clip.
    ///
    /// Reaction clips are made IN PLACE: horizontal root translation is removed and the yaw is
    /// normalised so frame 0 faces +Z. The pedestrian's own transform owns its position (the
    /// guardians/modulator hold it still during a reaction); a clip that walked the body away from
    /// it would snap back when the state exits.
    ///
    ///   Bake(bvhPath, "Assets/.../Resources/kimodo_react_x.anim", startSec, endSec)
    /// </summary>
    public static class KimodoReactionClipBaker
    {
        // Unity Humanoid slot -> SOMA bone, verbatim from S83KimodoReactionImport.BoneMap.
        private static readonly string[,] BoneMap =
        {
            { "Hips", "Hips" }, { "Spine", "Spine1" }, { "Chest", "Spine2" }, { "Neck", "Neck1" }, { "Head", "Head" },
            { "LeftShoulder", "LeftShoulder" }, { "RightShoulder", "RightShoulder" },
            { "LeftUpperArm", "LeftArm" }, { "RightUpperArm", "RightArm" },
            { "LeftLowerArm", "LeftForeArm" }, { "RightLowerArm", "RightForeArm" },
            { "LeftHand", "LeftHand" }, { "RightHand", "RightHand" },
            { "LeftUpperLeg", "LeftLeg" }, { "RightUpperLeg", "RightLeg" },
            { "LeftLowerLeg", "LeftShin" }, { "RightLowerLeg", "RightShin" },
            { "LeftFoot", "LeftFoot" }, { "RightFoot", "RightFoot" },
            { "LeftToes", "LeftToeBase" }, { "RightToes", "RightToeBase" },
        };

        private class Joint
        {
            public string name; public Joint parent; public Vector3 offset; public Transform t;
            public List<string> channels = new List<string>(); public int channelStart;
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Bake(string bvhPath, string assetPath, float startSec, float endSec)
        {
            List<Joint> joints; float frameTime; List<float[]> frames;
            Parse(bvhPath, out joints, out frameTime, out frames);
            float maxOffset = joints.Where(j => j.parent != null).Select(j => j.offset.magnitude).DefaultIfEmpty(0).Max();
            float scale = maxOffset > 5f ? 0.01f : 1f;   // centimetres vs metres
            int f0 = Mathf.Clamp(Mathf.RoundToInt(startSec / frameTime), 0, frames.Count - 1);
            int f1 = endSec > 0f ? Mathf.Clamp(Mathf.RoundToInt(endSec / frameTime), f0, frames.Count - 1) : frames.Count - 1;

            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("BvhRoot");
                SceneManager.MoveGameObjectToScene(root, scene);
                foreach (var j in joints)
                {
                    j.t = new GameObject(j.name).transform;
                    j.t.SetParent(j.parent != null ? j.parent.t : root.transform, false);
                    j.t.localPosition = new Vector3(-j.offset.x, j.offset.y, j.offset.z) * scale;
                }
                // Stand the rest pose up: a zero Hips offset would put the pelvis on the floor and
                // give the avatar a degenerate human scale.
                var hips = joints.First(j => j.name == "Hips");
                int yi = hips.channels.IndexOf("Yposition");
                if (yi >= 0 && hips.offset.y * scale < 0.3f)
                {
                    hips.t.localPosition = new Vector3(0f, frames[0][hips.channelStart + yi] * scale, 0f);
                }

                var present = new HashSet<string>(joints.Select(j => j.name));
                var human = new List<HumanBone>();
                for (int i = 0; i < BoneMap.GetLength(0); i++)
                {
                    if (!present.Contains(BoneMap[i, 1])) { return "FAIL: BVH has no bone '" + BoneMap[i, 1] + "'"; }
                    var hb = new HumanBone { humanName = BoneMap[i, 0], boneName = BoneMap[i, 1] };
                    hb.limit.useDefaultValues = true;
                    human.Add(hb);
                }
                var skeleton = new List<SkeletonBone>
                {
                    new SkeletonBone { name = root.name, position = Vector3.zero, rotation = Quaternion.identity, scale = Vector3.one },
                };
                skeleton.AddRange(joints.Select(j => new SkeletonBone
                {
                    name = j.name, position = j.t.localPosition, rotation = Quaternion.identity, scale = Vector3.one,
                }));
                var desc = new HumanDescription
                {
                    human = human.ToArray(), skeleton = skeleton.ToArray(),
                    upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                    armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
                };
                var avatar = AvatarBuilder.BuildHumanAvatar(root, desc);
                if (!avatar.isValid || !avatar.isHuman) { return "FAIL: avatar invalid"; }
                var handler = new HumanPoseHandler(avatar, root.transform);

                var muscleNames = HumanTrait.MuscleName.Select(ToCurveName).ToArray();
                var muscleCurves = muscleNames.Select(_ => new AnimationCurve()).ToArray();
                var rootT = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                var rootQ = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };

                var pose = new HumanPose();
                Quaternion yawFix = Quaternion.identity;
                for (int f = f0; f <= f1; f++)
                {
                    Apply(joints, frames[f], scale);
                    handler.GetHumanPose(ref pose);
                    if (f == f0)
                    {
                        var flat = Vector3.ProjectOnPlane(pose.bodyRotation * Vector3.forward, Vector3.up);
                        yawFix = flat.sqrMagnitude > 1e-4f ? Quaternion.FromToRotation(flat.normalized, Vector3.forward) : Quaternion.identity;
                    }
                    float t = (f - f0) * frameTime;
                    Quaternion q = yawFix * pose.bodyRotation;
                    rootT[0].AddKey(t, 0f);
                    rootT[1].AddKey(t, pose.bodyPosition.y);
                    rootT[2].AddKey(t, 0f);
                    rootQ[0].AddKey(t, q.x); rootQ[1].AddKey(t, q.y); rootQ[2].AddKey(t, q.z); rootQ[3].AddKey(t, q.w);
                    for (int m = 0; m < muscleCurves.Length; m++) { muscleCurves[m].AddKey(t, pose.muscles[m]); }
                }
                handler.Dispose();

                var clip = new AnimationClip { frameRate = 1f / frameTime, name = Path.GetFileNameWithoutExtension(assetPath) };
                for (int i = 0; i < 3; i++) { clip.SetCurve("", typeof(Animator), "RootT." + "xyz"[i], rootT[i]); }
                for (int i = 0; i < 4; i++) { clip.SetCurve("", typeof(Animator), "RootQ." + "xyzw"[i], rootQ[i]); }
                for (int m = 0; m < muscleCurves.Length; m++) { clip.SetCurve("", typeof(Animator), muscleNames[m], muscleCurves[m]); }
                string goals = AddStandingFootGoals(clip, (f1 - f0) * frameTime);
                if (goals != null) { return goals; }
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = false;
                settings.loopBlendOrientation = true;     // bake rotation into pose
                settings.loopBlendPositionY = true;       // bake height into pose
                settings.loopBlendPositionXZ = true;      // bake XZ into pose
                settings.keepOriginalOrientation = true;
                settings.keepOriginalPositionY = true;
                settings.keepOriginalPositionXZ = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);

                Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
                AssetDatabase.DeleteAsset(assetPath);
                AssetDatabase.CreateAsset(clip, assetPath);
                AssetDatabase.SaveAssets();
                return "baked " + assetPath + " frames " + f0 + ".." + f1 + " len=" + clip.length.ToString("F3")
                    + "s fps=" + clip.frameRate.ToString("F1") + " scale=" + scale;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>
        /// HumanPoseHandler gives no IK goals, and a clip without LeftFootT/Q / RightFootT/Q
        /// curves crossfades into a foot-IK state (the controller's Grounded, m_IKOnFeet: 1) from
        /// zero goals: the feet are pulled up to the body for the length of the blend and the legs
        /// fold in mid-air. The reaction states themselves run without foot IK, so the goals only
        /// matter during that exit blend, and every reaction clip ends standing -- constant
        /// standing-foot goals, read from a stock Humanoid clip's standing first frame, are enough.
        /// </summary>
        private const string StandingGoalSource = "Assets/CustomAnimations/S31Mixamo/point_backwards.fbx";

        private static string AddStandingFootGoals(AnimationClip clip, float length)
        {
            var source = AssetDatabase.LoadAllAssetsAtPath(StandingGoalSource).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview"));
            if (source == null) { return "FAIL: no standing-goal source clip at " + StandingGoalSource; }
            foreach (string goal in new[] { "LeftFootT", "LeftFootQ", "RightFootT", "RightFootQ" })
            {
                foreach (char axis in goal.EndsWith("Q") ? "xyzw" : "xyz")
                {
                    string name = goal + "." + axis;
                    var curve = AnimationUtility.GetEditorCurve(source, EditorCurveBinding.FloatCurve("", typeof(Animator), name));
                    if (curve == null) { return "FAIL: " + StandingGoalSource + " has no " + name + " curve"; }
                    float v = curve.Evaluate(0f);
                    clip.SetCurve("", typeof(Animator), name, AnimationCurve.Constant(0f, length, v));
                }
            }
            return null;
        }

        /// <summary>HumanTrait muscle names differ from the Animator curve names for fingers:
        /// "Left Thumb 1 Stretched" is bound as "LeftHand.Thumb.1 Stretched".</summary>
        private static string ToCurveName(string muscle)
        {
            var m = Regex.Match(muscle, @"^(Left|Right) (Thumb|Index|Middle|Ring|Little) (.+)$");
            return m.Success ? m.Groups[1].Value + "Hand." + m.Groups[2].Value + "." + m.Groups[3].Value : muscle;
        }

        private static void Parse(string path, out List<Joint> joints, out float frameTime, out List<float[]> frames)
        {
            var tokens = Regex.Split(File.ReadAllText(path), @"\s+").Where(s => s.Length > 0).ToArray();
            joints = new List<Joint>();
            Joint current = null; int i = 0, ch = 0, depth = 0, endDepth = -1;
            for (; i < tokens.Length; i++)
            {
                var tk = tokens[i];
                if (tk == "ROOT" || tk == "JOINT") { var j = new Joint { name = tokens[++i], parent = current }; joints.Add(j); current = j; }
                else if (tk == "End") { endDepth = depth; i++; }
                else if (tk == "{") { depth++; }
                else if (tk == "}")
                {
                    depth--;
                    if (endDepth >= 0 && depth == endDepth) { endDepth = -1; continue; }
                    current = current?.parent;
                }
                else if (tk == "OFFSET")
                {
                    var o = new Vector3(float.Parse(tokens[i + 1], Inv), float.Parse(tokens[i + 2], Inv), float.Parse(tokens[i + 3], Inv));
                    i += 3;
                    if (endDepth < 0) { current.offset = o; }
                }
                else if (tk == "CHANNELS")
                {
                    int n = int.Parse(tokens[++i]); current.channelStart = ch;
                    for (int k = 0; k < n; k++) { current.channels.Add(tokens[++i]); }
                    ch += n;
                }
                else if (tk == "MOTION") { break; }
            }
            int frameCount = int.Parse(tokens[i + 2]);
            frameTime = float.Parse(tokens[i + 5], Inv);
            i += 6;
            frames = new List<float[]>(frameCount);
            for (int f = 0; f < frameCount && i + ch <= tokens.Length; f++)
            {
                var row = new float[ch];
                for (int k = 0; k < ch; k++) { row[k] = float.Parse(tokens[i++], Inv); }
                frames.Add(row);
            }
        }

        // BVH is right-handed; mirror X for Unity.
        private static Quaternion Axis(char axis, float deg)
        {
            switch (axis)
            {
                case 'X': return Quaternion.AngleAxis(deg, Vector3.right);
                case 'Y': return Quaternion.AngleAxis(-deg, Vector3.up);
                default: return Quaternion.AngleAxis(-deg, Vector3.forward);
            }
        }

        private static void Apply(List<Joint> joints, float[] row, float scale)
        {
            foreach (var j in joints)
            {
                var q = Quaternion.identity; Vector3? pos = null;
                for (int k = 0; k < j.channels.Count; k++)
                {
                    string c = j.channels[k]; float v = row[j.channelStart + k];
                    if (c.EndsWith("rotation")) { q *= Axis(c[0], v); }
                    else
                    {
                        var pv = pos ?? Vector3.zero;
                        if (c[0] == 'X') pv.x = v; else if (c[0] == 'Y') pv.y = v; else pv.z = v;
                        pos = pv;
                    }
                }
                var lp = pos ?? j.offset;
                j.t.localPosition = new Vector3(-lp.x, lp.y, lp.z) * scale;
                j.t.localRotation = q;
            }
        }
    }
}
