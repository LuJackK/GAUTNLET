using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using V = UnityEngine.Vector3;
using Q = UnityEngine.Quaternion;

// Batch-mode entry points for the isolated art project. Run and RunOpen create new assets.
// ReviewClosed and ReviewOpen render the saved prefabs without rebuilding them.
public sealed partial class GrapplerBuilder
{
    GameObject g;
    Transform T(string name) => g.GetComponentsInChildren<Transform>().First(t => t.name == name);
    List<V> v = new();
    List<Vector2> uv = new();
    List<int> tri = new();
    List<BoneWeight> w = new();
    List<Transform> bones = new();
    int bone;
    void Bind(string name)
    {
        bones.Add(T(name));
        bone = bones.Count - 1;
    }

    void Face(int c, params V[] p)
    {
        int start = v.Count;
        foreach (var x in p)
        {
            v.Add(x);
            uv.Add(new Vector2((c + .5f) / 16, .5f));
            w.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1 });
        }

        for (int i = 2; i < p.Length; i++)
            tri.AddRange(new[] { start, start + i - 1, start + i });
    }

    const int ink = 0, dark = 1, iron = 2, steel = 3, silver = 4, white = 5, navy = 6, blue = 7, lit = 8, sky = 9, ice = 10, violet = 11;
    void Shell(V center, Q q, int n, float power, params (float y, float x, float z, int c, float offset)[] rings)
    {
        V[] last = null;
        foreach (var r in rings)
        {
            V[] row = new V[n];
            for (int i = 0; i < n; i++)
            {
                float a = (i + .5f) * Mathf.PI * 2 / n;
                float F(float x) => Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x) / Mathf.Cos(Mathf.PI / n), power);
                row[i] = center + q * new V(r.x * F(Mathf.Cos(a)), r.y, r.z * F(Mathf.Sin(a)) + r.offset);
            }

            if (last == null)
                Face(r.c, row);
            else
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    Face(r.c, last[i], row[i], row[j], last[j]);
                }

            last = row;
        }

        Face(rings.Last().c, last.Reverse().ToArray());
    }

    void Box(float x, float y, float z, float a, float b, float d, int c, float rot = 0, float bevel = .14f, float pitch = 0)
    {
        float h = b * .5f, u = a * .5f, l = d * .5f, f = Mathf.Min(h, u, l) * bevel;
        Shell(new V(x, y, z), Q.Euler(pitch, 0, rot), 8, .44f,
            (-h, u - f, l - f, c, 0),
            (-h + f, u, l, c, 0),
            (h - f, u, l, c, 0),
            (h, u - f, l - f, c, 0));
    }

    void Disk(V p, V axis, float radius, float height, int c, int n = 12)
    {
        float h = height / 2, f = Mathf.Min(h * .42f, radius * .14f);
        Shell(p, Q.FromToRotation(V.up, axis), n, 1,
            (-h, radius - f, radius - f, c, 0),
            (-h + f, radius, radius, c, 0),
            (h - f, radius, radius, c, 0),
            (h, radius - f, radius - f, c, 0));
    }

    int glassStart, glassEnd;
    void SmoothGlass(Mesh mesh)
    {
        var normals = mesh.normals;
        for (int i = glassStart; i < glassEnd; i++)
        {
            V p = v[i] - new V(0, 2.646f, .16f);
            normals[i] = new V(p.x, p.y * 1.35f, p.z).normalized;
        }

        mesh.normals = normals;
    }

    void Lens()
    {
        const int N = 20;
        V[] prev = null;
        void Ring(float z, float rx, float ry, float p, int color, float cy = 2.646f)
        {
            V[] row = new V[N];
            float F(float v) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v) / Mathf.Cos(Mathf.PI / N), p);
            for (int i = 0; i < N; i++)
            {
                float a = (i + .5f) * 2 * Mathf.PI / N;
                row[i] = new V(rx * F(Mathf.Cos(a)), cy + ry * F(Mathf.Sin(a)), z);
            }

            if (prev == null)
                Face(color, row.Reverse().ToArray());
            else
                for (int i = 0; i < N; i++)
                {
                    int j = (i + 1) % N;
                    float y = (row[i].y + row[j].y) * .5f - cy;
                    int col = color >= 0 ? color : z < .60f && i >= 2 && i <= 7 ? (z < .5f ? 14 : 13) : 12;
                    Face(col, prev[i], prev[j], row[j], row[i]);
                }

            prev = row;
        }

        Ring(-.443f, .152f, .136f, 1, blue);
        Ring(-.365f, .342f, .294f, 1, blue);
        Ring(-.21f, .487f, .418f, 1, lit);
        Ring(.012f, .552f, .456f, .96f, lit);
        Ring(.233f, .514f, .444f, .87f, lit);
        Ring(.34f, .462f, .378f, .77f, lit);
        Ring(.368f, .431f, .344f, .72f, navy);
        Ring(.397f, .418f, .328f, .72f, dark);
        glassStart = v.Count;
        Ring(.48f, .378f, .294f, .74f, -1);
        Ring(.564f, .278f, .213f, .8f, -1);
        Ring(.609f, .148f, .112f, .9f, -1);
        Face(12, prev);
        glassEnd = v.Count;
        foreach (int s in new[]
        {
            -1,
            1
        }

        )
            Box(.148f * s, 2.646f, .609f, .052f, .183f, .036f, ice, open ? 19 : -19, .55f);
    }

    void Magnet(V p, V axis, float size)
    {
        Disk(p, axis, .256f * size, .153f * size, steel);
        Disk(p + axis * .078f * size, axis, .20f * size, .032f * size, dark);
        Disk(p + axis * .10f * size, axis, .133f * size, .018f * size, ice);
    }

    // Each hose segment and its raised ribs follow exactly one bone.
    void Hose(V p, V axis, float length, float radius, int count)
    {
        Disk(p + axis * length / 2, axis, radius * .87f, length, dark, 10);
        for (int i = 0; i < count; i++)
        {
            float step = length / count;
            Disk(p + axis * ((i + .5f) * step), axis, radius, step * .82f, iron, 10);
        }
    }

    void Grappler()
    {
        Bind("UpperArm.L");
        var shoulder = T("UpperArm.L");
        var elbow = T("LowerArm.L");
        V a = shoulder.up, b = elbow.up;
        Magnet(shoulder.position + a * .066f, a, .94f);
        V start = shoulder.position + a * (open ? .265f : .225f);
        Hose(start, a, V.Distance(start, elbow.position), .143f, 4);
        Bind("LowerArm.L");
        V p = elbow.position;
        Disk(p, b, .136f, .16f, dark, 10);
        Hose(p, b, .39f, .143f, 3);
        Disk(p + b * .4f, b, open ? .192f : .174f, .106f, blue);
        if (open)
            Disk(p + b * .348f, b, .17f, .035f, steel);
        Disk(p + b * .456f, b, .153f, .04f, silver);
        Disk(p + b * .49f, b, .118f, .05f, ink);
        Disk(p + b * .52f, b, .079f, .022f, ice);
        // Sweep a chamfered section out from the hub, then curl the tips inward.
        for (int i = 0; i < 3; i++)
        {
            Q q = elbow.rotation * Q.Euler(0, 120 * i + (open ? 45 : 15), 0);
            Shell(p, q, 8, .48f,
                (.405f, .064f, .055f, dark, .14f),
                (.49f, .077f, .074f, violet, .188f),
                (.615f, .077f, .069f, violet, open ? .292f : .257f),
                (.756f, .067f, .059f, violet, open ? .306f : .251f),
                (open ? .896f : .85f, .046f, .041f, violet, open ? .248f : .177f),
                (open ? .95f : .887f, .024f, .02f, silver, open ? .18f : .102f));
            Disk(p + q * new V(0, .485f, .19f), q * V.right, .055f, .165f, dark, 8);
            Disk(p + q * new V(0, .485f, .19f), q * V.right, .032f, .18f, silver, 8);
        }
    }

    void OriginalHead()
    {
        Lens();
        foreach (int s in new[] { -1, 1 })
        {
            Disk(new V(s * .54f, 2.616f, .026f), V.right, .142f, .107f, iron);
            Disk(new V(s * .596f, 2.616f, .026f), V.right, .095f, .032f, silver);
        }
    }

    void Model()
    {
        Bind("Hips");
        Shell(new V(0, 0, -.26f), Q.identity, 10, .65f,
            (.54f, .48f, .31f, navy, 0),
            (.62f, .557f, .37f, blue, 0),
            (.832f, .515f, .357f, lit, 0),
            (.89f, .452f, .31f, blue, 0));
        Bind("Abdomen");
        Magnet(new V(0, .917f, -.25f), V.up, .96f);
        Bind("Torso");
        Magnet(new V(0, 1.215f, -.235f), V.down, .96f);
        Shell(new V(0, 0, -.20f), Q.identity, 12, .76f,
            (1.242f, .444f, .36f, navy, 0),
            (1.322f, .51f, .41f, blue, 0),
            (1.915f, .552f, .438f, lit, .035f),
            (2.015f, .467f, .35f, lit, .052f));
        Magnet(new V(0, 2.016f, -.114f), V.up, .81f);
        Bind("Head");
        Disk(new V(0, 2.219f, .015f), V.down, .27f, .087f, steel);
        if (headStudy)
            HeadStudyMesh();
        else
            OriginalHead();

        Bind("UpperArm.R");
        var arm = T("UpperArm.R");
        Magnet(arm.position + arm.up * .084f, arm.up, 1.05f);
        Bind("LowerArm.R");
        Magnet(T("ModularGauntlet").position + new V(.44f, .051f, -.925f), new V(.14f, .159f, -.978f).normalized, 1.05f);
        Grappler();
        foreach (int s in new[]
        {
            -1,
            1
        }

        )
        {
            string side = s > 0 ? ".R" : ".L";
            Bind("UpperLeg" + side);
            var thigh = T("UpperLeg" + side);
            Hose(thigh.position, thigh.up, .306f, .161f, 3);
            Bind("LowerLeg" + side);
            var shin = T("LowerLeg" + side);
            Hose(shin.position, shin.up, .196f, .157f, 2);
            Bind("Foot" + side);
            Shell(new V(s * .425f, 0, -.155f), Q.identity, 8, .46f,
                (-.045f, .253f, .417f, ink, 0),
                (.0f, .293f, .458f, dark, 0),
                (.068f, .293f, .458f, dark, 0),
                (.176f, .285f, .441f, blue, 0),
                (.226f, .22f, .33f, lit, -.036f));
        }
    }

    readonly string revision;
    string dir => "Assets/Art/Testing/" + revision + "/";

    bool open => revision != "Grappler01";
    bool headStudy => revision == Tv || revision == Orbit || revision == Iris || revision == Apollo;

    GrapplerBuilder(string version)
    {
        revision = version;
    }

    string prefab => dir + revision + ".prefab";

    public static void Run() => new GrapplerBuilder("Grappler01").Build();
    public static void RunOpen() => new GrapplerBuilder("Grappler02").Build();
    void Build()
    {
        if (!Application.isBatchMode)
            throw new System.InvalidOperationException("Build in Unity batch mode.");
        if (Directory.Exists(dir))
            throw new System.InvalidOperationException("Choose a new revision folder to preserve existing designs.");
        Directory.CreateDirectory(dir);
        AssetDatabase.Refresh();
        g = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Testing/RelayMini/RelayMini Player.prefab"));
        g.name = revision;
        Object.DestroyImmediate(T("Counter Glove").gameObject);
        Model();
        var m = new Mesh
        {
            name = revision
        };
        m.SetVertices(v);
        m.SetUVs(0, uv);
        m.SetTriangles(tri, 0);
        m.boneWeights = w.ToArray();
        m.bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray();
        m.RecalculateNormals();
        SmoothGlass(m);
        m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, dir + revision + ".asset");
        var sm = g.GetComponentInChildren<SkinnedMeshRenderer>();
        sm.bones = bones.ToArray();
        sm.sharedMesh = m;
        sm.updateWhenOffscreen = true;
        var tex = new Texture2D(16, 1, TextureFormat.RGBA32, false);
        int k = 0;
        foreach (string h in "080F21 18243D 394969 70849E A9BCD2 E8F4FC 0C226C 1635BD 2450FA 639EFF B3FFFF 7737FA 071530 102D58 2A5587 7196C4".Split(' '))
        {
            ColorUtility.TryParseHtmlString("#" + h, out var col);
            tex.SetPixel(k++, 0, col);
        }

        if (revision == Orbit || revision == Apollo)
        {
            k = bronze;
            string visor = revision == Apollo ? "783808 D98816 FFB631 FFF9D8" : "823407 E6770A FFBD32 FFF4BD";
            foreach (string h in visor.Split(' '))
            {
                ColorUtility.TryParseHtmlString("#" + h, out var col);
                tex.SetPixel(k++, 0, col);
            }
        }
        tex.Apply();
        File.WriteAllBytes(dir + "Signal.png", tex.EncodeToPNG());
        AssetDatabase.Refresh();
        var im = (TextureImporter)AssetImporter.GetAtPath(dir + "Signal.png");
        im.mipmapEnabled = false;
        im.filterMode = FilterMode.Point;
        im.textureCompression = TextureImporterCompression.Uncompressed;
        im.SaveAndReimport();
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.SetFloat("_Smoothness", .27f);
        mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "Signal.png");
        AssetDatabase.CreateAsset(mat, dir + "Signal.mat");
        sm.sharedMaterial = mat;
        PrefabUtility.SaveAsPrefabAsset(g, prefab);
        Object.DestroyImmediate(g);
        AssetDatabase.SaveAssets();
        Review();
    }

    public static void ReviewClosed() => new GrapplerBuilder("Grappler01").Review();
    public static void ReviewOpen() => new GrapplerBuilder("Grappler02").Review();
    void Review()
    {
        if (!Application.isBatchMode)
            throw new System.InvalidOperationException("Run the preview in Unity batch mode.");
        string output = Path.GetFileName(Path.GetDirectoryName(prefab));
        Directory.CreateDirectory(output);
        var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(prefab));
        var sm = root.GetComponentInChildren<SkinnedMeshRenderer>();
        var clips = root.GetComponent<Animator>().runtimeAnimatorController.animationClips.Distinct().ToArray();
        var report = new List<string>();
        if (sm.sharedMesh.boneWeights.Any(weight => weight.weight0 != 1f) || sm.bones.Any(t => !t))
            throw new System.Exception("Invalid rigid mesh binding");
        report.Add(revision + " | " + clips.Length + " clips | " + sm.sharedMesh.triangles.Length / 3 + " body triangles | rigid weights verified");
        report.Add("Camera belongs to the player setup and is intentionally omitted from the art prefab.");
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.49f, .54f, .64f);
        void LightAt(float x, float y, float strength, Color c)
        {
            var lt = new GameObject().AddComponent<Light>();
            lt.type = LightType.Directional;
            lt.transform.rotation = Q.Euler(x, y, 0);
            lt.color = c;
            lt.intensity = strength;
        }

        LightAt(38, 148, 1.42f, new Color(1, .96f, .9f));
        LightAt(12, 32, 1.65f, new Color(.57f, .78f, 1));
        LightAt(15, 240, .79f, Color.white);
        var cam = new GameObject().AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.112f, .146f, .211f);
        cam.orthographic = true;
        var rt = new RenderTexture(1120, 960, 24);
        rt.antiAliasing = 4;
        cam.targetTexture = rt;
        var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        var frozen = new Mesh();
        var still = new GameObject();
        still.AddComponent<MeshFilter>().sharedMesh = frozen;
        still.AddComponent<MeshRenderer>().sharedMaterial = sm.sharedMaterial;
        sm.enabled = false;
        var baseline = root.GetComponentsInChildren<Transform>().Select(t => (t, t.localPosition, t.localRotation, t.localScale)).ToArray();
        foreach (var clip in clips)
        {
            foreach (var x in baseline)
            {
                x.t.localPosition = x.localPosition;
                x.t.localRotation = x.localRotation;
                x.t.localScale = x.localScale;
            }

            var name = clip.name.Split('|').Last();
            var missing = AnimationUtility.GetCurveBindings(clip).Where(b => b.path != "" && !root.transform.Find(b.path)).Select(b => b.path).Distinct().ToArray();
            if (missing.Any(path => path != "Camera"))
                throw new System.Exception(name + " missing rig binding");
            int steps = Mathf.Max(1, Mathf.CeilToInt(clip.length * clip.frameRate));
            for (int j = 0; j <= steps; j++)
            {
                clip.SampleAnimation(root, clip.length * j / steps);
                sm.BakeMesh(frozen);
                if (!(frozen.bounds.size.magnitude < 7 && frozen.bounds.size.y > .5f) || frozen.vertices.Any(p => !(p.sqrMagnitude < 100)))
                    throw new System.Exception(name + " invalid pose " + j);
            }

            report.Add(name + " | " + (steps + 1) + " samples | missing paths: " + (missing.Length == 0 ? "none" : string.Join(", ", missing)));
            clip.SampleAnimation(root, clip.length * .45f);
            sm.BakeMesh(frozen);
            var angles = headStudy ? new[] { 0, -36, -90, -145, 180, 360, 330, 225 }
                                   : new[] { 0, -36, -90, -145, 180, 35, -60 };
            foreach (int angle in name == "Idle" ? angles : new[] { -26 })
            {
                var bounds = frozen.bounds;
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>())
                    bounds.Encapsulate(mr.bounds);
                var target = bounds.center;
                cam.orthographicSize = Mathf.Max(1.86f, bounds.extents.y + .24f, bounds.extents.x * .96f);
                if (angle > 180)
                {
                    var head = sm.bones.First(t => t.name == "Head");
                    target = head.position + new V(0, .30f, -.09f);
                    cam.orthographicSize = .77f;
                }
                if (angle == -60)
                {
                    var claw = sm.bones.First(t => t.name == "LowerArm.L");
                    target = claw.position + claw.up * .42f;
                    cam.orthographicSize = .82f;
                }

                cam.transform.position = target + Q.Euler(-8, angle, 0) * V.forward * 8;
                cam.transform.LookAt(target);
                cam.Render();
                RenderTexture.active = rt;
                shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                shot.Apply();
                File.WriteAllBytes(output + "/" + name + angle + ".png", shot.EncodeToPNG());
            }
        }

        File.WriteAllLines(output + "/validation.txt", report);
        RenderTexture.active = null;
        cam.targetTexture = null;
        rt.Release();
    }
}
