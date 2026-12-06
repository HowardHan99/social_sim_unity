using System.Collections.Generic;
using UnityEngine;

namespace SEAN.Valdrada
{
    /// <summary>
    /// Holds the uniform values of the Valdrada native materials (shaders translated from the web client declare no
    /// Properties block, so Unity would not serialize anything set on the material) and applies them whenever the scene
    /// is enabled, in edit and play mode. Filled by ValdradaNative.Build (Assets/Editor/ClaudeTmp/ValdradaNative.cs).
    /// Matrices are stored already transposed for the translated code.
    /// </summary>
    [ExecuteAlways]
    public class ValdradaMaterialBinder : MonoBehaviour
    {
        [System.Serializable] public class F { public string n; public float v; }
        [System.Serializable] public class V { public string n; public Vector4 v; }
        [System.Serializable] public class M { public string n; public Matrix4x4 v; }
        [System.Serializable] public class A { public string n; public List<Vector4> v = new List<Vector4>(); }
        [System.Serializable] public class T { public string n; public Texture v; }
        [System.Serializable]
        public class Entry
        {
            public Material mat;
            public List<F> floats = new List<F>();
            public List<F> ints = new List<F>();
            public List<V> vecs = new List<V>();
            public List<M> mats = new List<M>();
            public List<A> arrs = new List<A>();
            public List<T> texs = new List<T>();
        }

        public List<Entry> entries = new List<Entry>();
        public Vector4 sunDirUnity = new Vector4(0.5856f, 0.6691f, -0.4575f, 0);
        // the web client's day sky (ENV.skyAmbient / fog colour) as Unity ambient: set explicitly, so no lighting bake is needed
        public Color ambientSky = new Color(0.55f, 0.65f, 0.78f), ambientHorizon = new Color(0.62f, 0.66f, 0.70f), ambientGround = new Color(0.36f, 0.34f, 0.32f);
        public float ambientScale = 1f;
        static Cubemap skyCube;

        void OnEnable() { Apply(); }

        public void Apply()
        {
            // ambient probe from the three sky colours (Trilight would need the GI system to bake it)
            var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
            sh.AddAmbientLight((ambientSky + ambientHorizon + ambientGround) / 3f * ambientScale);
            sh.AddDirectionalLight(Vector3.up, (ambientSky - ambientGround) * 0.5f * ambientScale, 1f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
            RenderSettings.ambientProbe = sh;
            // reflections: the skybox rendered into a cubemap once
            if (skyCube == null && RenderSettings.skybox != null)
            {
                var go = new GameObject("skyCubeCam") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<Camera>();
                cam.cullingMask = 0; cam.clearFlags = CameraClearFlags.Skybox; cam.enabled = false;
                skyCube = new Cubemap(128, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
                cam.RenderToCubemap(skyCube);
                DestroyImmediate(go);
            }
            if (skyCube != null)
            {
                RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
                RenderSettings.customReflection = skyCube;
            }
            Shader.SetGlobalVector("_InstanceColor", Vector4.one);
            // runtime masks the web client generates on the fly (building hide mask, near/vegetation masks): all zero = nothing hidden.
            // Unbound they default to grey, and TOWERFX (vHide > 0.5) would discard every tower.
            string[] zeroMasks = { "uHide", "nearMask", "vgMask" };
            foreach (var n in zeroMasks) Shader.SetGlobalTexture(n, Texture2D.blackTexture);
            foreach (var e in entries)
            {
                if (e.mat == null) continue;
                foreach (var n in zeroMasks) e.mat.SetTexture(n, Texture2D.blackTexture);
                foreach (var x in e.floats) e.mat.SetFloat(x.n, x.v);
                foreach (var x in e.ints) e.mat.SetInt(x.n, (int)x.v);
                foreach (var x in e.vecs) e.mat.SetVector(x.n, x.v);
                foreach (var x in e.mats) e.mat.SetMatrix(x.n, x.v);
                foreach (var x in e.arrs) if (x.v.Count > 0) e.mat.SetVectorArray(x.n, x.v);
                foreach (var x in e.texs) if (x.v != null) e.mat.SetTexture(x.n, x.v);
                e.mat.SetVector("_InstanceColor", Vector4.one);
                // GP31 ground photo layers are sampler2DArrays (t_gpA / t_gpN) the port does not carry yet: unbound they sample
                // black and every near ground pixel turned black. gpReady = 0 is the web client's own fallback (calibrated tones).
                if (e.mat.HasProperty("gpReady") || e.floats.Exists(x => x.n == "gpReady")) e.mat.SetFloat("gpReady", 0f);
            }
        }
    }
}
