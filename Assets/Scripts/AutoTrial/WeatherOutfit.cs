using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Weather clothing for any humanoid pedestrian, built at runtime with no clothing assets.
    ///
    /// Each garment is a shell grown from the pedestrian's own skinned mesh: the vertices are pushed
    /// out along their normals by the garment's thickness, the triangles are kept only where they
    /// belong to the garment (chosen by each vertex's dominant bone and its height on the body), and
    /// the shell is skinned to the same bones with the same bind poses, so it follows the walk cycle
    /// exactly. Hair under a hood or a beanie is cut away so it does not poke through.
    ///
    ///   rain  rain jacket in a glossy colour, hood up; about half the people who have a free right
    ///         hand carry an open umbrella instead of the hood
    ///   snow  puffer jacket, long trousers, gloves and boots; most wear a beanie or a hood, many a scarf
    ///
    /// The choices are seeded by the pedestrian's name, so reruns dress everyone the same way.
    /// WeatherOutfitter adds this to every humanoid in the scene when the weather is rain or snow.
    /// </summary>
    [DefaultExecutionOrder(10003)]
    public class WeatherOutfit : MonoBehaviour
    {
        public string weather = "rain";

        private Animator animator;
        private Transform umbrella;
        private float umbrellaWeight;
        private uint seed;

        // behaviour (v10): posture, puddle side-steps, umbrella courtesy, breath
        private enum Posture { None, Hunch, Pockets }
        private Posture posture = Posture.None;
        private float postureWeight, puddleOffset, umbrellaDodge;
        private bool realClothes, dressed;
        private Vector3 lastPos;
        private float speed;
        private static readonly List<WeatherOutfit> Umbrellas = new List<WeatherOutfit>();

        private enum Part { None, Torso, Shoulder, UpperArm, LowerArm, Hand, Neck, Head, UpperLeg, LowerLeg, Foot }

        private struct V
        {
            public Part part;
            public Vector3 p;      // posed world position at dressing time
            public Vector3 n;      // posed world normal
            public float t;        // metres per mesh unit
        }

        private IEnumerator Start()
        {
            yield return null;
            yield return null;
            animator = GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) { yield break; }
            if (!animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            yield return null;
            // name + where the pedestrian starts: several walkers share a prefab name, and scripted
            // start positions are the same on every rerun
            Vector3 p0 = transform.position;
            var sw = GetComponentInParent<ScriptedWalker>();
            string who = sw != null && !string.IsNullOrEmpty(sw.label) ? "walker:" + sw.label : transform.root.name + "/" + name;
            seed = Hash(who + "@" + Mathf.RoundToInt(p0.x * 4f) + "," + Mathf.RoundToInt(p0.z * 4f));
            try { Dress(); }
            catch (System.Exception e) { Debug.LogWarning("[Outfit] failed on '" + name + "': " + e.Message); }
        }

        private static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h = (h ^ c) * 16777619; }
            return h;
        }

        private float Rand(int salt)
        {
            uint h = seed ^ (uint)(salt * 2654435761u);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }

        private T Pick<T>(T[] a, int salt) { return a[Mathf.Min(a.Length - 1, (int)(Rand(salt) * a.Length))]; }

        // ---------------------------------------------------------------- body landmarks
        private float feetY, hipsY, neckY, eyeY, crownY;
        private Vector3 headC, fwd;

        private Vector3 Bone(HumanBodyBones b, Vector3 fallback)
        {
            Transform t = animator.GetBoneTransform(b);
            return t != null ? t.position : fallback;
        }

        private void Landmarks()
        {
            Vector3 head = Bone(HumanBodyBones.Head, transform.position + Vector3.up * 1.55f);
            Vector3 neck = Bone(HumanBodyBones.Neck, head - Vector3.up * 0.1f);
            Vector3 hips = Bone(HumanBodyBones.Hips, transform.position + Vector3.up * 0.95f);
            Vector3 lf = Bone(HumanBodyBones.LeftFoot, transform.position), rf = Bone(HumanBodyBones.RightFoot, transform.position);
            feetY = Mathf.Min(lf.y, rf.y) - 0.08f;
            hipsY = hips.y; neckY = neck.y;
            Transform le = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            eyeY = le != null ? le.position.y : head.y + 0.09f;
            crownY = eyeY + 0.13f;
            headC = new Vector3(head.x, eyeY - 0.01f, head.z);
            fwd = Vector3.ProjectOnPlane(animator.transform.forward, Vector3.up).normalized;
            Transform hb = animator.GetBoneTransform(HumanBodyBones.Head);
            if (hb != null)
            {
                // the head bone's own facing, from the eyes when there are any
                Vector3 f = le != null ? Vector3.ProjectOnPlane(le.position - head, Vector3.up) : Vector3.zero;
                if (f.sqrMagnitude > 1e-4f && Vector3.Dot(f.normalized, fwd) > 0.3f) { fwd = Vector3.Slerp(fwd, f.normalized, 0.5f).normalized; }
            }
        }

        private static readonly Dictionary<HumanBodyBones, Part> PartOf = new Dictionary<HumanBodyBones, Part>();

        private static Part Classify(HumanBodyBones b)
        {
            if (PartOf.Count == 0)
            {
                foreach (HumanBodyBones h in System.Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (h == HumanBodyBones.LastBone) { continue; }
                    string n = h.ToString();
                    Part p = Part.None;
                    if (h == HumanBodyBones.Hips || h == HumanBodyBones.Spine || h == HumanBodyBones.Chest || h == HumanBodyBones.UpperChest) p = Part.Torso;
                    else if (n.EndsWith("Shoulder")) p = Part.Shoulder;
                    else if (n.EndsWith("UpperArm")) p = Part.UpperArm;
                    else if (n.EndsWith("LowerArm")) p = Part.LowerArm;
                    else if (n.EndsWith("Hand") || n.Contains("Thumb") || n.Contains("Index") || n.Contains("Middle") || n.Contains("Ring") || n.Contains("Little")) p = Part.Hand;
                    else if (h == HumanBodyBones.Neck) p = Part.Neck;
                    else if (h == HumanBodyBones.Head || h == HumanBodyBones.Jaw || n.EndsWith("Eye")) p = Part.Head;
                    else if (n.EndsWith("UpperLeg")) p = Part.UpperLeg;
                    else if (n.EndsWith("LowerLeg")) p = Part.LowerLeg;
                    else if (n.EndsWith("Foot") || n.EndsWith("Toes")) p = Part.Foot;
                    PartOf[h] = p;
                }
            }
            Part r;
            return PartOf.TryGetValue(b, out r) ? r : Part.None;
        }

        // ---------------------------------------------------------------- garments
        private delegate bool Keep(V v);
        private delegate float Thick(V v);

        private class Garment
        {
            public string name; public Color color; public float thick, gloss; public Keep keep;
            public Thick thickAt;   // overrides thick per vertex (metres)
            public int smooth;      // Taubin smoothing passes: irons out the body's own contours
        }

        // A loose coat: close at the shoulders, wider down to an A-line hem, sleeves a little loose.
        private Thick CoatThick(float shoulder, float hemExtra, float sleeve, float hemBelowHips)
        {
            float chestY = neckY - 0.2f, hemY = hipsY - hemBelowHips;
            return v =>
            {
                switch (v.part)
                {
                    case Part.UpperArm: return sleeve;
                    case Part.LowerArm: return sleeve * 1.15f;
                    case Part.Neck: return shoulder * 0.8f;
                    case Part.Shoulder: return shoulder;
                    default: return shoulder + hemExtra * Mathf.Clamp01((chestY - v.p.y) / Mathf.Max(0.05f, chestY - hemY));
                }
            };
        }

        private bool IsJacket(V v, float hemBelowHips)
        {
            switch (v.part)
            {
                case Part.Torso: case Part.Shoulder: case Part.UpperArm: case Part.LowerArm: return v.p.y > hipsY - hemBelowHips;
                case Part.Neck: return v.p.y < neckY + 0.03f;
                case Part.UpperLeg: return v.p.y > hipsY - hemBelowHips;
                default: return false;
            }
        }

        // Rocketbox shirts and trousers are separate pieces of the body mesh, so a coat grown from
        // them splits at the waist; a band a little outside the coat there closes the gap.
        private Garment Waistband(Color c, float gloss, Thick coat)
        {
            return new Garment
            {
                name = "Waistband", color = c, gloss = gloss, smooth = 4,
                keep = v => (v.part == Part.Torso || v.part == Part.UpperLeg) && v.p.y > hipsY - 0.08f && v.p.y < hipsY + 0.2f,
                thickAt = v => coat(v) + 0.012f,
            };
        }

        private bool InHood(V v)
        {
            if (v.part == Part.Neck) { return true; }
            if (v.part != Part.Head) { return false; }
            Vector3 d = v.p - headC;
            float front = Vector3.Dot(Vector3.ProjectOnPlane(d, Vector3.up).normalized, fwd);
            bool face = front > 0.42f && v.p.y < crownY - 0.04f && v.p.y > eyeY - 0.12f;
            return !face;
        }

        private bool InBeanie(V v) { return v.part == Part.Head && v.p.y > eyeY + 0.045f; }

        private bool InScarf(V v)
        {
            if (v.part == Part.Neck) { return v.p.y < neckY + 0.06f; }
            if (v.part == Part.Torso || v.part == Part.Shoulder) { return v.p.y > neckY - 0.07f && Mathf.Abs(Vector3.Dot(v.p - headC, Vector3.Cross(Vector3.up, fwd))) < 0.12f; }
            if (v.part == Part.Head) { return v.p.y < eyeY - 0.1f && Vector3.Dot(Vector3.ProjectOnPlane(v.p - headC, Vector3.up).normalized, fwd) < -0.1f; }
            return false;
        }

        private static readonly Color[] RainColors = {
            new Color(0.95f, 0.75f, 0.08f), new Color(0.10f, 0.16f, 0.32f), new Color(0.70f, 0.10f, 0.10f), new Color(0.22f, 0.30f, 0.18f),
            new Color(0.06f, 0.06f, 0.07f), new Color(0.05f, 0.40f, 0.42f), new Color(0.35f, 0.42f, 0.52f), new Color(0.85f, 0.35f, 0.10f) };
        private static readonly Color[] PufferColors = {
            new Color(0.05f, 0.05f, 0.06f), new Color(0.09f, 0.12f, 0.24f), new Color(0.45f, 0.07f, 0.09f), new Color(0.25f, 0.28f, 0.18f),
            new Color(0.20f, 0.20f, 0.22f), new Color(0.62f, 0.55f, 0.44f), new Color(0.30f, 0.08f, 0.16f), new Color(0.80f, 0.80f, 0.78f) };
        private static readonly Color[] KnitColors = {
            new Color(0.75f, 0.12f, 0.12f), new Color(0.85f, 0.82f, 0.75f), new Color(0.15f, 0.15f, 0.17f), new Color(0.12f, 0.30f, 0.55f),
            new Color(0.85f, 0.55f, 0.10f), new Color(0.35f, 0.45f, 0.30f), new Color(0.55f, 0.20f, 0.45f) };
        private static readonly Color[] UmbrellaColors = {
            new Color(0.04f, 0.04f, 0.05f), new Color(0.08f, 0.12f, 0.35f), new Color(0.75f, 0.10f, 0.12f), new Color(0.95f, 0.78f, 0.10f),
            new Color(0.10f, 0.35f, 0.20f), new Color(0.45f, 0.20f, 0.55f) };

        private bool RightHandFree()
        {
            // anything else that poses the arms (phone, reaction gestures, stroller, wheelchair, walker,
            // cane, dog lead, hand-holding) keeps them; such people get the hood instead of an umbrella
            string n = (transform.root.name + " " + name).ToLowerInvariant();
            foreach (string k in new[] { "wheelchair", "child", "mpfb", "stroller", "walker", "older_adult", "cane", "dog", "cycl" })
            {
                // "walker" here is the walking-frame user, not ScriptedWalker (a component, not in the name)
                if (n.Contains(k)) { return false; }
            }
            // the components that actually pose the arms (helpers every pedestrian carries do not count)
            var busy = new HashSet<string> { "PhoneBehaviour", "ReactionDirector", "StrollerBehaviour", "CyclistGripIK", "CyclistGripIKHelper",
                                             "S89ContactIK", "ReactionGesturePose", "S31AssertiveGestureTrigger" };
            foreach (var mb in transform.root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null && busy.Contains(mb.GetType().Name)) { return false; }
            }
            return true;
        }

        private void Dress()
        {
            Landmarks();
            // peds24 bodies already wear real jackets and coats: only add what they lack (hood, umbrella,
            // beanie, scarf, gloves) and leave their clothes alone
            realClothes = (transform.root.name + " " + name).ToLowerInvariant().Contains("peds24");
            bool rightFree = RightHandFree();
            var gs = new List<Garment>();
            bool hood = false, beanie = false, umb = false, pockets = false;
            Thick outer = v => 0f;
            if (weather == "rain")
            {
                Color c = Pick(RainColors, 1);
                umb = rightFree && Rand(2) < 0.55f;
                float hem = Rand(12) < 0.5f ? 0.24f : 0.34f;   // hip-length jacket or a longer coat
                if (!realClothes)
                {
                    Thick coat = CoatThick(0.03f, 0.06f, 0.035f, hem);
                    gs.Add(new Garment { name = "RainJacket", color = c, gloss = 0.75f, keep = v => IsJacket(v, hem), thickAt = coat, smooth = 10 });
                    gs.Add(Waistband(c, 0.75f, coat));
                }
                if (!umb && !realClothes) { hood = true; gs.Add(new Garment { name = "Hood", color = c, thick = 0.05f, gloss = 0.75f, keep = InHood, smooth = 8 }); }
                if (umb) { MakeUmbrella(Pick(UmbrellaColors, 3)); }
                // no umbrella: shoulders up, head down against the rain
                if (!umb) { posture = Posture.Hunch; }
            }
            else if (weather == "snow")
            {
                Color c = Pick(PufferColors, 1);
                float hem = Rand(12) < 0.6f ? 0.12f : 0.34f;   // short puffer or a long down coat
                if (!realClothes)
                {
                    Thick coat = CoatThick(0.05f, 0.04f, 0.05f, hem);
                    outer = v => IsJacket(v, hem) ? coat(v) : 0f;
                    gs.Add(new Garment { name = "Puffer", color = c, gloss = 0.35f, keep = v => IsJacket(v, hem), thickAt = coat, smooth = 8 });
                    gs.Add(Waistband(c, 0.35f, coat));
                    Color tr = Pick(new[] { new Color(0.08f, 0.08f, 0.09f), new Color(0.12f, 0.16f, 0.26f), new Color(0.30f, 0.27f, 0.24f) }, 4);
                    gs.Add(new Garment { name = "Trousers", color = tr, thick = 0.014f, gloss = 0.1f, smooth = 3,
                        keep = v => (v.part == Part.UpperLeg || v.part == Part.LowerLeg || (v.part == Part.Torso && v.p.y < hipsY + 0.02f)) && v.p.y > feetY + 0.2f });
                    gs.Add(new Garment { name = "Boots", color = new Color(0.17f, 0.11f, 0.07f), thick = 0.02f, gloss = 0.3f, smooth = 2,
                        keep = v => v.part == Part.Foot || (v.part == Part.LowerLeg && v.p.y < feetY + 0.24f) });
                }
                // hands in pockets (both hands free) or gloves
                pockets = rightFree && Rand(14) < 0.55f;
                if (pockets) { posture = Posture.Pockets; }
                else if (Rand(5) < 0.85f) { gs.Add(new Garment { name = "Gloves", color = Pick(new[] { new Color(0.05f, 0.05f, 0.05f), Pick(KnitColors, 6) }, 7), thick = 0.007f, gloss = 0.15f, keep = v => v.part == Part.Hand }); }
                float h = Rand(8);
                float headTop = 0f;
                if (h < 0.62f) { beanie = true; headTop = 0.025f; gs.Add(new Garment { name = "Beanie", color = Pick(KnitColors, 9), thick = 0.025f, gloss = 0.05f, keep = InBeanie, smooth = 3 }); }
                else if (h < 0.85f && !realClothes) { hood = true; headTop = 0.06f; gs.Add(new Garment { name = "Hood", color = c, thick = 0.06f, gloss = 0.35f, keep = InHood, smooth = 8 }); }
                if (Rand(10) < 0.6f) { gs.Add(new Garment { name = "Scarf", color = Pick(KnitColors, 11), thick = 0.08f, gloss = 0.05f, keep = InScarf, smooth = 5 }); }
                // a dusting of snow on the shoulders and the top of the head
                if (Rand(15) < 0.75f)
                {
                    Thick o = outer; float ht = headTop;
                    gs.Add(new Garment { name = "Snow", color = new Color(0.95f, 0.96f, 0.98f), gloss = 0.25f, smooth = 2,
                        keep = v => v.n.y > 0.72f && ((ht > 0f && v.part == Part.Head && v.p.y > eyeY + 0.06f) || ((v.part == Part.Shoulder || v.part == Part.UpperArm) && v.p.y > neckY - 0.1f)),
                        thickAt = v => (v.part == Part.Head ? ht : o(v)) + (realClothes ? 0.018f : 0.012f) });
                }
                MakeBreath();
            }
            if (weather == "rain") { WetLook(); }
            lastPos = transform.position;
            if (gs.Count == 0) { dressed = true; return; }

            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (smr.sharedMesh == null || smr.name.StartsWith("Outfit_")) { continue; }
                if (!smr.sharedMesh.isReadable) { Debug.LogWarning("[Outfit] mesh not readable: " + smr.sharedMesh.name); continue; }
                string sn = smr.name.ToLowerInvariant();
                if (sn.Contains("eye") || sn.Contains("lash") || sn.Contains("brow") || sn.Contains("teeth") || sn.Contains("tongue")) { continue; }
                bool hairSmr = sn.Contains("hair");
                V[] vs = Classify(smr);
                if (vs == null) { continue; }
                if (hood || beanie) { CutHair(smr, vs, hairSmr, hood); }
                if (hairSmr) { continue; }
                foreach (var g in gs) { Shell(smr, vs, g); }
            }
            Debug.Log("[Outfit] " + weather + " on '" + transform.root.name + "': " + string.Join(", ", gs.ConvertAll(g => g.name)) + (umbrella != null ? ", Umbrella" : "")
                + (posture != Posture.None ? ", posture " + posture : "") + (realClothes ? " (own clothes)" : ""));
            dressed = true;
        }

        // Rain-soaked: everything a little darker and glossier (instanced materials, this pedestrian only).
        private void WetLook()
        {
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                if (r.name.StartsWith("Outfit_") || (umbrella != null && r.transform.IsChildOf(umbrella))) { continue; }
                foreach (var m in r.materials)
                {
                    if (m == null || m.name.ToLowerInvariant().Contains("hair") || m.name.ToLowerInvariant().Contains("opacity") || m.name.ToLowerInvariant().Contains("lash")) { continue; }
                    if (m.HasProperty("_Glossiness")) { m.SetFloat("_Glossiness", Mathf.Max(m.GetFloat("_Glossiness"), 0.55f)); }
                    if (m.HasProperty("roughnessFactor")) { m.SetFloat("roughnessFactor", m.GetFloat("roughnessFactor") * 0.55f); }
                    if (m.HasProperty("_Color")) { m.color = m.color * new Color(0.85f, 0.85f, 0.87f, 1f); }
                    if (m.HasProperty("baseColorFactor")) { m.SetColor("baseColorFactor", m.GetColor("baseColorFactor") * new Color(0.85f, 0.85f, 0.87f, 1f)); }
                }
            }
        }

        // Breath clouds in the cold: a small puff from the mouth every few seconds, drifting forward and fading.
        private static Material breathMat;

        private void MakeBreath()
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) { return; }
            if (breathMat == null)
            {
                const int N = 64;
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x, y), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                        float a = Mathf.Clamp01(1f - d); a *= a;
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                }
                tex.Apply();
                var sh = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended");
                breathMat = new Material(sh) { mainTexture = tex, name = "Breath" };
                if (sh != null && sh.name == "Particles/Standard Unlit")
                {
                    breathMat.SetFloat("_Mode", 2f);   // fade
                    breathMat.SetOverrideTag("RenderType", "Transparent");
                    breathMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    breathMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    breathMat.SetInt("_ZWrite", 0);
                    breathMat.EnableKeyword("_ALPHABLEND_ON");
                    breathMat.renderQueue = 3000;
                }
            }
            var go = new GameObject("Breath");
            go.transform.SetParent(head, false);
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            go.transform.position = new Vector3(head.position.x, eyeY - 0.09f, head.position.z) + f * 0.11f;
            go.transform.rotation = Quaternion.LookRotation(f + Vector3.down * 0.15f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 2.6f + Rand(16) * 0.8f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startColor = new Color(1f, 1f, 1f, 0.32f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.02f;
            main.maxParticles = 40;
            main.randomizeRotationDirection = 1f;
            main.prewarm = false;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 7, 7, 1, 0.01f) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f; shape.radius = 0.01f;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 3.2f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.5f, 0.35f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = breathMat;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            ps.randomSeed = seed;
            ps.useAutoRandomSeed = false;
            // start out of phase with the others
            ps.Simulate(Rand(17) * main.duration, true, true);
            ps.Play();
        }

        private V[] Classify(SkinnedMeshRenderer smr)
        {
            Mesh m = smr.sharedMesh;
            Transform[] bones = smr.bones;
            if (bones == null || bones.Length == 0) { return null; }
            var parts = new Part[bones.Length];
            var map = new Dictionary<Transform, HumanBodyBones>();
            foreach (HumanBodyBones h in System.Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (h == HumanBodyBones.LastBone) { continue; }
                Transform t = animator.GetBoneTransform(h);
                if (t != null && !map.ContainsKey(t)) { map[t] = h; }
            }
            for (int i = 0; i < bones.Length; i++)
            {
                // a non-humanoid bone (twist, helper) takes the part of its nearest humanoid ancestor
                Transform t = bones[i];
                parts[i] = Part.None;
                while (t != null)
                {
                    HumanBodyBones h;
                    if (map.TryGetValue(t, out h)) { parts[i] = Classify(h); break; }
                    t = t.parent;
                }
            }
            Vector3[] verts = m.vertices, nrm = m.normals;
            BoneWeight[] bw = m.boneWeights;
            Matrix4x4[] bp = m.bindposes;
            if (bw == null || bw.Length != verts.Length) { return null; }
            var outv = new V[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                int b = bw[i].boneIndex0;
                if (b < 0 || b >= bones.Length || bones[b] == null) { continue; }
                Matrix4x4 k = bones[b].localToWorldMatrix * bp[b];
                outv[i] = new V { part = parts[b], p = k.MultiplyPoint3x4(verts[i]), n = nrm.Length == verts.Length ? k.MultiplyVector(nrm[i]).normalized : Vector3.zero, t = k.MultiplyVector(Vector3.up).magnitude };
            }
            return outv;
        }

        private void Shell(SkinnedMeshRenderer smr, V[] vs, Garment g)
        {
            Mesh src = smr.sharedMesh;
            var tris = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                if (IsHairSubmesh(smr, s)) { continue; }
                int[] t = src.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (g.keep(vs[t[i]]) && g.keep(vs[t[i + 1]]) && g.keep(vs[t[i + 2]])) { tris.Add(t[i]); tris.Add(t[i + 1]); tris.Add(t[i + 2]); }
                }
            }
            if (tris.Count < 30) { return; }
            Vector3[] v = src.vertices, n = src.normals;
            if (n.Length != v.Length) { return; }

            // weld the UV-seam duplicates so the shell neither cracks nor smooths apart at seams
            float unit = 1f;
            foreach (var x in vs) { if (x.t > 1e-6f) { unit = x.t; break; } }
            float q = 0.0008f / unit;
            var canon = new int[v.Length];
            var rep = new List<int>();
            var key = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x / q), Mathf.RoundToInt(v[i].y / q), Mathf.RoundToInt(v[i].z / q));
                int c;
                if (!key.TryGetValue(k, out c)) { c = rep.Count; key[k] = c; rep.Add(i); }
                canon[i] = c;
            }
            int C = rep.Count;
            var N = new Vector3[C];
            for (int i = 0; i < v.Length; i++) { N[canon[i]] += n[i]; }
            var used = new bool[C];
            var nb = new List<int>[C];
            var edges = new Dictionary<long, int>();
            for (int i = 0; i < tris.Count; i += 3)
            {
                for (int j = 0; j < 3; j++)
                {
                    int a = canon[tris[i + j]], b = canon[tris[i + (j + 1) % 3]];
                    used[a] = true;
                    if (a == b) { continue; }
                    if (nb[a] == null) { nb[a] = new List<int>(6); }
                    if (nb[b] == null) { nb[b] = new List<int>(6); }
                    if (!nb[a].Contains(b)) { nb[a].Add(b); nb[b].Add(a); }
                    long e = (long)Mathf.Min(a, b) * C + Mathf.Max(a, b);
                    int cnt; edges.TryGetValue(e, out cnt); edges[e] = cnt + 1;
                }
            }
            var edge = new bool[C];
            foreach (var kv in edges) { if (kv.Value == 1) { edge[(int)(kv.Key / C)] = true; edge[(int)(kv.Key % C)] = true; } }

            var P = new Vector3[C];
            for (int c = 0; c < C; c++)
            {
                int i = rep[c];
                float th = g.thickAt != null ? g.thickAt(vs[i]) : g.thick;
                P[c] = v[i] + N[c].normalized * (th / (vs[i].t > 1e-6f ? vs[i].t : unit));
            }
            // Taubin smoothing (shrink-free): rim vertices only follow the rim, so hems stay put
            var Q = new Vector3[C];
            for (int it = 0; it < g.smooth * 2; it++)
            {
                float f = (it % 2 == 0) ? 0.5f : -0.53f;
                for (int c = 0; c < C; c++)
                {
                    Q[c] = P[c];
                    if (!used[c] || nb[c] == null) { continue; }
                    Vector3 sum = Vector3.zero; int k = 0;
                    foreach (int o in nb[c]) { if (!edge[c] || edge[o]) { sum += P[o]; k++; } }
                    if (k > 0) { Q[c] = P[c] + f * (sum / k - P[c]); }
                }
                var t = P; P = Q; Q = t;
            }
            var NN = new Vector3[C];
            for (int i = 0; i < tris.Count; i += 3)
            {
                int a = canon[tris[i]], b = canon[tris[i + 1]], c = canon[tris[i + 2]];
                Vector3 fn = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
                NN[a] += fn; NN[b] += fn; NN[c] += fn;
            }
            var nv = new Vector3[v.Length];
            var nn = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                int c = canon[i];
                nv[i] = used[c] ? P[c] : v[i];
                nn[i] = used[c] && NN[c].sqrMagnitude > 1e-12f ? NN[c].normalized : n[i];
                // faces wound the same way as the body, so the normal faces out; flip if not
                if (used[c] && Vector3.Dot(nn[i], n[i]) < 0f) { nn[i] = -nn[i]; }
            }
            var mesh = new Mesh { name = "Outfit_" + g.name };
            if (v.Length > 65000) { mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; }
            mesh.vertices = nv;
            mesh.normals = nn;
            mesh.boneWeights = src.boneWeights;
            mesh.bindposes = src.bindposes;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject("Outfit_" + g.name);
            go.transform.SetParent(smr.transform.parent, false);
            go.transform.localPosition = smr.transform.localPosition;
            go.transform.localRotation = smr.transform.localRotation;
            go.transform.localScale = smr.transform.localScale;
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = mesh;
            r.bones = smr.bones;
            r.rootBone = smr.rootBone;
            r.updateWhenOffscreen = true;
            r.sharedMaterial = Mat(g.color, g.gloss);
        }

        private static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        private static Material Mat(Color c, float gloss)
        {
            string key = ColorUtility.ToHtmlStringRGB(c) + gloss.ToString("F2");
            Material m;
            if (mats.TryGetValue(key, out m)) { return m; }
            m = new Material(Shader.Find("Standard")) { name = "Outfit_" + key };
            m.color = c;
            m.SetFloat("_Glossiness", gloss);
            m.SetFloat("_Metallic", 0f);
            mats[key] = m;
            return m;
        }

        private static bool IsHairSubmesh(SkinnedMeshRenderer smr, int s)
        {
            var ms = smr.sharedMaterials;
            if (s >= ms.Length || ms[s] == null) { return false; }
            string n = ms[s].name.ToLowerInvariant();
            return n.Contains("opacity") || n.Contains("hair") || n.Contains("lash");
        }

        private void CutHair(SkinnedMeshRenderer smr, V[] vs, bool wholeSmr, bool hood)
        {
            Mesh src = smr.sharedMesh;
            Mesh m = null;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                if (!wholeSmr && !IsHairSubmesh(smr, s)) { continue; }
                int[] t = src.GetTriangles(s);
                var keep = new List<int>(t.Length);
                for (int i = 0; i < t.Length; i += 3)
                {
                    bool covered = false;
                    for (int j = 0; j < 3 && !covered; j++) { covered = HairCovered(vs[t[i + j]], hood); }
                    if (!covered) { keep.Add(t[i]); keep.Add(t[i + 1]); keep.Add(t[i + 2]); }
                }
                if (keep.Count == t.Length) { continue; }
                if (m == null) { m = Instantiate(src); m.name = src.name + "_outfit"; }
                m.SetTriangles(keep, s);
            }
            if (m != null) { smr.sharedMesh = m; }
        }

        private bool HairCovered(V v, bool hood)
        {
            if (v.part != Part.Head && v.part != Part.Neck && v.part != Part.Torso && v.part != Part.Shoulder) { return false; }
            Vector3 d = Vector3.ProjectOnPlane(v.p - headC, Vector3.up);
            bool lash = d.sqrMagnitude > 1e-6f && Vector3.Dot(d.normalized, fwd) > 0.6f && Mathf.Abs(v.p.y - eyeY) < 0.03f;
            if (lash) { return false; }
            if (hood) { return true; }
            return v.p.y > eyeY + 0.03f;
        }

        // ---------------------------------------------------------------- umbrella
        private const float CanopyR = 0.5f, CanopyDrop = 0.17f, ShaftLen = 0.92f, GripFromBottom = 0.12f;

        private void MakeUmbrella(Color c)
        {
            umbrella = new GameObject("Umbrella").transform;
            Umbrellas.Add(this);
            umbrella.SetParent(transform, false);
            var canopy = new GameObject("Canopy");
            canopy.transform.SetParent(umbrella, false);
            canopy.transform.localPosition = Vector3.up * (ShaftLen - GripFromBottom);
            canopy.AddComponent<MeshFilter>().sharedMesh = CanopyMesh();
            canopy.AddComponent<MeshRenderer>().sharedMaterial = Mat(c, 0.7f);
            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(shaft.GetComponent<Collider>());
            shaft.name = "Shaft";
            shaft.transform.SetParent(umbrella, false);
            shaft.transform.localScale = new Vector3(0.016f, ShaftLen * 0.5f, 0.016f);
            shaft.transform.localPosition = Vector3.up * (ShaftLen * 0.5f - GripFromBottom);
            shaft.GetComponent<MeshRenderer>().sharedMaterial = Mat(new Color(0.12f, 0.12f, 0.12f), 0.6f);
            var grip = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(grip.GetComponent<Collider>());
            grip.name = "Grip";
            grip.transform.SetParent(umbrella, false);
            grip.transform.localScale = new Vector3(0.032f, 0.07f, 0.032f);
            grip.transform.localPosition = Vector3.up * -0.02f;
            grip.GetComponent<MeshRenderer>().sharedMaterial = Mat(new Color(0.2f, 0.12f, 0.06f), 0.4f);
            umbrella.gameObject.SetActive(false);
        }

        private static Mesh canopyMesh;

        private static Mesh CanopyMesh()
        {
            if (canopyMesh != null) { return canopyMesh; }
            const int ribs = 8, rings = 4;
            var v = new List<Vector3> { Vector3.zero };
            for (int r = 1; r <= rings; r++)
            {
                float f = r / (float)rings;
                for (int i = 0; i < ribs * 2; i++)
                {
                    float a = i * Mathf.PI / ribs;
                    // panels sag a little between the ribs
                    float sag = (i % 2 == 1) ? 0.9f : 1f;
                    float rad = CanopyR * f * (i % 2 == 1 ? 0.96f : 1f);
                    v.Add(new Vector3(Mathf.Cos(a) * rad, -CanopyDrop * f * f * sag - (i % 2 == 1 ? 0.012f * f : 0f), Mathf.Sin(a) * rad));
                }
            }
            int seg = ribs * 2;
            var t = new List<int>();
            for (int i = 0; i < seg; i++) { int a = 1 + i, b = 1 + (i + 1) % seg; t.AddRange(new[] { 0, b, a }); }
            for (int r = 1; r < rings; r++)
            {
                int o0 = 1 + (r - 1) * seg, o1 = 1 + r * seg;
                for (int i = 0; i < seg; i++)
                {
                    int a = o0 + i, b = o0 + (i + 1) % seg, c = o1 + i, d = o1 + (i + 1) % seg;
                    t.AddRange(new[] { a, b, d, a, d, c });
                }
            }
            // the underside: its own vertices, wound the other way, so each side gets its own normals
            int nv0 = v.Count, nt0 = t.Count;
            for (int i = 0; i < nv0; i++) { v.Add(v[i]); }
            for (int i = 0; i < nt0; i += 3) { t.Add(nv0 + t[i]); t.Add(nv0 + t[i + 2]); t.Add(nv0 + t[i + 1]); }
            canopyMesh = new Mesh { name = "UmbrellaCanopy" };
            canopyMesh.SetVertices(v);
            canopyMesh.SetTriangles(t, 0);
            canopyMesh.RecalculateNormals();
            canopyMesh.RecalculateBounds();
            return canopyMesh;
        }

        private void OnDestroy() { Umbrellas.Remove(this); }

        private void LateUpdate()
        {
            if (!dressed || animator == null) { return; }
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 pos = transform.position;
            Vector3 vel = Vector3.ProjectOnPlane(pos - lastPos, Vector3.up) / dt;
            speed = Mathf.Lerp(speed, vel.magnitude, 0.2f);
            lastPos = pos;
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 u = Vector3.up, r = Vector3.Cross(u, f);
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);

            // 1. step around puddles and potholes ahead (visual: the whole body shifts sideways from the
            //    scripted path by at most 0.5 m and comes back)
            float want = 0f;
            if (speed > 0.3f && hips != null)
            {
                foreach (Vector3 q in CommercialEnvironment.Puddles)
                {
                    float dx = q.x - pos.x, dz = q.y - pos.z;
                    float ahead = dx * f.x + dz * f.z, lat = dx * r.x + dz * r.z;
                    if (ahead < -0.3f || ahead > 2.6f) { continue; }
                    float clear = q.z + 0.24f;
                    if (Mathf.Abs(lat - puddleOffset) >= clear) { continue; }
                    float a = lat - clear, b = lat + clear;
                    float w = Mathf.Abs(a) < Mathf.Abs(b) ? a : b;
                    if (Mathf.Abs(w) > Mathf.Abs(want)) { want = w; }
                }
                want = Mathf.Clamp(want, -0.5f, 0.5f);
            }
            puddleOffset = Mathf.MoveTowards(puddleOffset, want, dt * 0.55f);
            if (hips != null && Mathf.Abs(puddleOffset) > 1e-4f) { hips.position += r * puddleOffset; }

            // 2. posture: hunched against the rain, or hands in coat pockets in the cold
            if (posture != Posture.None)
            {
                postureWeight = Mathf.MoveTowards(postureWeight, 1f, dt * 2f);
                float lean = posture == Posture.Hunch ? 7f : 3f, nod = posture == Posture.Hunch ? 10f : 4f;
                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
                if (chest != null) { chest.rotation = Quaternion.AngleAxis(lean * postureWeight, r) * chest.rotation; }
                if (head != null) { head.rotation = Quaternion.AngleAxis(nod * postureWeight, r) * head.rotation; }
                if (posture == Posture.Pockets && hips != null)
                {
                    foreach (bool right in new[] { true, false })
                    {
                        float sgn = right ? 1f : -1f;
                        Vector3 pocket = hips.position + f * 0.1f + r * (0.17f * sgn) + u * 0.02f;
                        ReactionGesturePose.Arm(animator, right, pocket, (-u + f * 0.35f).normalized, -r * sgn, (-f * 0.6f + r * sgn).normalized, postureWeight * 0.92f);
                    }
                }
            }

            // 3. umbrella: held over the head; raised and tipped away when another umbrella passes close
            if (umbrella == null) { return; }
            Transform shoulder = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (shoulder == null || hand == null) { return; }
            umbrellaWeight = Mathf.MoveTowards(umbrellaWeight, 1f, dt * 4f);
            Vector3 away = Vector3.zero; float near = 9f;
            foreach (var o in Umbrellas)
            {
                if (o == this || o == null || o.umbrella == null) { continue; }
                Vector3 d = Vector3.ProjectOnPlane(pos - o.transform.position, Vector3.up);
                if (d.magnitude < near) { near = d.magnitude; away = d.normalized; }
            }
            umbrellaDodge = Mathf.MoveTowards(umbrellaDodge, near < 1.6f ? 1f : 0f, dt * 2.5f);
            Vector3 target = shoulder.position + f * 0.2f - u * (0.2f - 0.1f * umbrellaDodge) - r * 0.04f;
            ReactionGesturePose.Arm(animator, true, target, (f - u * 0.2f).normalized, -r, (-u + r * 0.6f).normalized, umbrellaWeight);
            Transform middle = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            Vector3 grip = middle != null ? Vector3.Lerp(hand.position, middle.position, 0.6f) : hand.position + f * 0.05f;
            umbrella.position = grip;
            // the shaft leans a little forward and in, over the head; away from a passing umbrella
            Vector3 s = (u - f * 0.06f - r * 0.16f + away * (0.55f * umbrellaDodge)).normalized;
            umbrella.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(f, s), s);
            if (!umbrella.gameObject.activeSelf) { umbrella.gameObject.SetActive(true); }
        }
    }
}
