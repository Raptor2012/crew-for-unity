using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Crew
{
    [InitializeOnLoad]
    static class Characters
    {
        const string Folder = "Packages/com.raptor2012.crew/Editor/Characters/";
        const int Size = 192;
        const double Frame = 1.0 / 30, Blend = .32;
        const int MaxBones = 32;
        static readonly int Skin = Shader.PropertyToID("_CrewBones");
        static readonly int Look = Shader.PropertyToID("_CrewLook");
        static readonly int Motion = Shader.PropertyToID("_CrewMotion");
        static readonly int Tint = Shader.PropertyToID("_CrewTint");
        // What is where in looks.png: each material, photographed as a ball in the portraits' own studio.
        static readonly string[] Looks = { "builder", "Warm porcelain", "Ink enamel", "Safety lacquer", "coder", "Indigo acetate", "lighting", "Graphite rubber", "Silver reflector", "painter", "Raspberry felt", "Spun brass", "Bone lacquer", "interface", "effects", "Smoked visor", "sound", "lead" };

        sealed class Body
        {
            public Agent agent;
            public string role, state;
            public GameObject go, rig;
            public Mesh mesh;
            public Transform[] bones, nodes;
            public Matrix4x4[] bind, matrices = new Matrix4x4[MaxBones];
            public Vector3[] fromPos, fromScale;
            public Quaternion[] fromRot;
            public MaterialPropertyBlock[] surfaces;
            public RenderTexture picture;
            public Matrix4x4 view, projection;
            public double since, shown, drawn;
        }

        static readonly Dictionary<string, Body> bodies = new Dictionary<string, Body>();
        static readonly Dictionary<string, Texture2D> faces = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>();
        static readonly List<string> expired = new List<string>();
        static Scene stage;
        static CommandBuffer commands;
        static Material material;
        static double nextCleanup;

        static Characters()
        {
            EditorApplication.update += Cleanup;
            // With domain reload disabled Unity can retain the material but drop
            // its texture bindings. Rebuild the preview stage after each transition.
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode || change == PlayModeStateChange.EnteredPlayMode)
                {
                    Clear();
                    CrewWindow.RepaintOpen();
                }
            };
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
        }

        public static Texture2D Face(string role)
        {
            if (!faces.TryGetValue(role, out var icon) || !icon)
                faces[role] = icon = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Portraits/" + role + ".png");
            return icon;
        }

        static void Drop(Body b)
        {
            if (b.picture) { b.picture.Release(); Object.DestroyImmediate(b.picture); }
            if (b.mesh) Object.DestroyImmediate(b.mesh);
            if (b.go) Object.DestroyImmediate(b.go);
        }

        static void Clear()
        {
            foreach (var b in bodies.Values) Drop(b);
            bodies.Clear();
            if (stage.IsValid()) EditorSceneManager.ClosePreviewScene(stage);
            commands?.Release();
            commands = null;
            if (material) Object.DestroyImmediate(material);
            clips.Clear();
        }

        static void Cleanup()
        {
            if (bodies.Count == 0 || EditorApplication.timeSinceStartup < nextCleanup) return;
            var now = EditorApplication.timeSinceStartup;
            nextCleanup = now + 2;
            expired.Clear();
            foreach (var pair in bodies)
                if (now - pair.Value.shown > 2 || State.Find(pair.Key) == null) expired.Add(pair.Key);
            foreach (var key in expired) { Drop(bodies[key]); bodies.Remove(key); }
        }

        static bool Ready()
        {
            if (material && stage.IsValid())
            {
                if (!material.GetTexture("_CrewLooks"))
                    material.SetTexture("_CrewLooks", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "looks.png"));
                return material.GetTexture("_CrewLooks") != null;
            }
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.raptor2012.crew/Editor/CrewCharacter.shader");
            if (!shader || !shader.isSupported) return false;
            stage = EditorSceneManager.NewPreviewScene();
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_CrewLooks", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "looks.png"));
            commands = new CommandBuffer { name = "Crew portraits" };
            foreach (var state in new[] { "idle", "editing", "waiting" })
                clips[state] = AssetDatabase.LoadAllAssetsAtPath(Folder + state + ".fbx").OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));
            return material.GetTexture("_CrewLooks") != null;
        }

        static Body Make(Agent a)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + a.Role + ".fbx");
            if (!prefab) return null;
            var b = new Body { agent = a, role = a.Role };
            b.go = Object.Instantiate(prefab);
            b.go.hideFlags = HideFlags.HideAndDontSave;
            SceneManager.MoveGameObjectToScene(b.go, stage);
            var skin = b.go.GetComponentInChildren<SkinnedMeshRenderer>();
            if (!skin || !skin.sharedMesh || skin.bones.Length > MaxBones) { Drop(b); return null; }
            skin.enabled = false;
            b.bones = skin.bones;
            b.bind = skin.sharedMesh.bindposes;
            b.nodes = b.go.GetComponentsInChildren<Transform>();
            b.rig = (b.nodes.FirstOrDefault(t => t.name == "Root")?.parent ?? b.go.transform).gameObject;   // clips are written from here
            b.fromPos = new Vector3[b.nodes.Length]; b.fromRot = new Quaternion[b.nodes.Length]; b.fromScale = new Vector3[b.nodes.Length];
            // Bind indices and weights once. Each live frame uploads a small palette of bone matrices.
            b.mesh = Object.Instantiate(skin.sharedMesh);
            b.mesh.hideFlags = HideFlags.HideAndDontSave;
            var weights = b.mesh.boneWeights;
            var indices = new List<Vector4>(weights.Length);
            var values = new List<Vector4>(weights.Length);
            foreach (var w in weights)
            {
                indices.Add(new Vector4(w.boneIndex0,w.boneIndex1,w.boneIndex2,w.boneIndex3));
                values.Add(new Vector4(w.weight0,w.weight1,w.weight2,w.weight3));
            }
            b.mesh.SetUVs(1, indices); b.mesh.SetUVs(2, values);
            var mats = skin.sharedMaterials;
            b.surfaces = new MaterialPropertyBlock[b.mesh.subMeshCount];
            for (var i = 0; i < b.surfaces.Length; i++)
            {
                var source = i < mats.Length ? mats[i] : null;
                var look = Mathf.Max(0, Array.IndexOf(Looks, source ? source.name.Replace(" satin elastomer", "") : ""));
                (b.surfaces[i] = new MaterialPropertyBlock()).SetVector(Look, new Vector4(look % 6, look / 6, 0, 0));
            }
            // The portraits' own framing: about head height, from a little above and to the side.
            const float half = .715f;
            var aim = new Vector3(0, 1.03f, 0);
            var eye = aim + Quaternion.Euler(-11.5f,-14,0) * Vector3.forward * 6;
            b.view = Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(eye,Quaternion.LookRotation(aim-eye),Vector3.one).inverse;
            b.projection = Matrix4x4.Ortho(-half,half,-half,half,1,12);
            var desc = new RenderTextureDescriptor(Size,Size,RenderTextureFormat.ARGB32,16) { msaaSamples=8, sRGB=true };
            desc.msaaSamples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            b.picture = new RenderTexture(desc) { hideFlags=HideFlags.HideAndDontSave, filterMode=FilterMode.Bilinear };
            return b;
        }

        public static bool Moving
        {
            get
            {
                var now = EditorApplication.timeSinceStartup;
                foreach (var b in bodies.Values) if (now-b.shown < .5) return true;
                return false;
            }
        }

        public static Texture Of(Agent a)
        {
            if (a.Human) return null;
            bool waiting = Bridge.Waiting.Any(j => j.agent == a.id);
            if (!Ready()) return Face(a.Role);
            if (!bodies.TryGetValue(a.id,out var b) || !b.go || !b.mesh || !b.picture || b.agent != a || b.role != a.Role)
            {
                if (b != null) { Drop(b); bodies.Remove(a.id); }
                b = Make(a);
                if (b == null) return Face(a.Role);
                bodies[a.id] = b;
            }
            b.shown = EditorApplication.timeSinceStartup;
            var state = waiting || a.Thinking ? "waiting" : a.Working ? "editing" : "idle";
            if (b.shown-b.drawn >= (state == "idle" ? Frame * 2 : Frame) || b.state != state) Draw(b,state);
            return b.picture;
        }

        static void Draw(Body b,string state)
        {
            var now = b.shown;
            if (state != b.state)
            {
                for (var i=0;i<b.nodes.Length;i++)
                {
                    var n=b.nodes[i]; b.fromPos[i]=n.localPosition; b.fromRot[i]=n.localRotation; b.fromScale[i]=n.localScale;
                }
                b.since=now; b.state=state;
            }
            b.drawn=now;
            if (clips.TryGetValue(state,out var clip) && clip && clip.length>0)
            {
                // Separate performers even when a whole team joins on the same frame.
                float offset = (uint)b.agent.id.GetHashCode() % 997 / 997f;
                float tempo = state == "waiting" ? .82f : state == "editing" ? 1.14f : .9f;
                clip.SampleAnimation(b.rig, ((float)(now-b.since)*tempo + offset*clip.length)%clip.length);
            }
            var t = Mathf.SmoothStep(0,1,(float)((now-b.since)/Blend));
            if (t<1) for (var i=0;i<b.nodes.Length;i++)
            {
                var n=b.nodes[i]; n.localPosition=Vector3.Lerp(b.fromPos[i],n.localPosition,t);
                n.localRotation=Quaternion.Slerp(b.fromRot[i],n.localRotation,t);
                n.localScale=Vector3.Lerp(b.fromScale[i],n.localScale,t);
            }
            for (var i=0;i<b.bones.Length;i++) b.matrices[i]=b.bones[i].localToWorldMatrix*b.bind[i];
            commands.Clear();
            commands.SetRenderTarget(b.picture);
            commands.ClearRenderTarget(true,true,Color.clear);
            commands.SetViewProjectionMatrices(b.view,b.projection);
            commands.SetGlobalVector(Tint,b.agent.Tint);
            commands.SetGlobalVector(Motion, new Vector4((float)((now-b.since)%60),
                state == "editing" ? 1 : 0, state == "waiting" ? 1 : 0, t));
            commands.DrawProcedural(Matrix4x4.identity,material,1,MeshTopology.Triangles,3);
            commands.SetGlobalMatrixArray(Skin,b.matrices);
            for (var i=0;i<b.surfaces.Length;i++)
                commands.DrawMesh(b.mesh,Matrix4x4.identity,material,i,0,b.surfaces[i]);
            Graphics.ExecuteCommandBuffer(commands);
        }
    }

    class CharacterImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Packages/com.raptor2012.crew/Editor/Characters/")) return;
            var t=(TextureImporter)assetImporter;
            if (assetPath.EndsWith("looks.png"))
            {
                t.sRGBTexture=false; t.mipmapEnabled=false; t.wrapMode=TextureWrapMode.Clamp; t.npotScale=TextureImporterNPOTScale.None;
                t.textureCompression=TextureImporterCompression.Uncompressed;
                return;
            }
            t.alphaIsTransparency=true; t.mipmapEnabled=true; t.filterMode=FilterMode.Trilinear;
            t.textureCompression=TextureImporterCompression.Uncompressed;
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith("Packages/com.raptor2012.crew/Editor/Characters/")) return;
            var m=(ModelImporter)assetImporter;
            m.animationType=ModelImporterAnimationType.Generic;
            m.isReadable=true; m.importCameras=m.importLights=false;
            m.animationCompression=ModelImporterAnimationCompression.Optimal;
        }
    }
}

