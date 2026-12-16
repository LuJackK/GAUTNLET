using UnityEditor.SceneManagement;
using UnityEngine;
using V = UnityEngine.Vector3;
using Q = UnityEngine.Quaternion;

public sealed partial class GrapplerBuilder
{
    const string Tv = "GrapplerTV", Orbit = "GrapplerOrbit", Iris = "GrapplerIris";
    const int bronze = 12, amber = 13, gold = 14, glint = 15;

    public static void BuildHeads() => HeadStudy(true);
    public static void ReviewHeads() => HeadStudy(false);

    static void HeadStudy(bool build)
    {
        if (!Application.isBatchMode)
            throw new System.InvalidOperationException("Run the head study in Unity batch mode.");
        foreach (var id in new[] { Tv, Orbit, Iris })
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var builder = new GrapplerBuilder(id);
            if (build) builder.Build();
            else builder.Review();
        }
    }

    // Work in a face-local frame, accounting for the rig's upward head tilt.
    static readonly V HeadCenter = new V(0, 2.64f, .046f);
    static readonly Q FaceTilt = Q.Euler(16, 0, 0);
    static readonly Q Forward = Q.Euler(90, 0, 0);

    void HeadStudyMesh()
    {
        int start = v.Count;
        switch (revision)
        {
            case Tv: Television(); break;
            case Orbit: SpaceHelmet(); break;
            case Iris: CameraHead(); break;
        }
        for (int i = start; i < v.Count; i++)
            v[i] = HeadCenter + FaceTilt * v[i];
    }

    void Television()
    {
        // Tapered CRT cabinet, inset rubber gasket and slightly convex screen.
        Shell(V.zero, Forward, 16, .29f,
            (-.41f, .36f, .247f, navy, 0),
            (-.33f, .47f, .32f, blue, 0),
            (.14f, .573f, .37f, lit, 0),
            (.29f, .573f, .37f, blue, 0),
            (.344f, .526f, .33f, lit, 0),
            (.348f, .488f, .292f, navy, 0),
            (.372f, .465f, .272f, iron, 0),
            (.404f, .392f, .222f, ink, 0),
            (.419f, .295f, .159f, ink, 0));
        foreach (var s in new[] { -1, 1 })
        {
            Box(s * .195f, .052f, .42f, .085f, .158f, .019f, ice, 0, .35f);
            Box(s * .087f, -.082f, .421f, .04f, .04f, .018f, ice);
            for (int i = 0; i < 3; i++)
                Box(s * (.553f - .016f * i), .035f, .078f - .073f * i, .03f, .166f, .032f, navy);
            V axis = new V(s * .68f, .77f, 0).normalized;
            V socket = new V(s * .05f, .374f, -.045f);
            float length = s > 0 ? .31f : .226f;
            Disk(socket + axis * length / 2, axis, .017f, length, steel, 8);
            Disk(socket + axis * length, axis, .034f, .058f, ice, 8);
        }
        Box(0, -.12f, .42f, .141f, .04f, .018f, ice);
        Disk(new V(0, .355f, -.045f), V.up, .122f, .09f, dark);
        Box(0, -.385f, 0, .42f, .074f, .34f, navy);
        for (int i = -2; i <= 2; i++)
            Box(.094f * i, 0, -.412f, .045f, .22f, .023f, dark);
    }

    void SpaceHelmet()
    {
        Shell(V.zero, Q.identity, 12, .68f,
            (-.391f, .324f, .316f, navy, -.045f),
            (-.234f, .466f, .424f, blue, -.04f),
            (.115f, .512f, .465f, lit, -.022f),
            (.299f, .456f, .412f, lit, -.025f),
            (.427f, .301f, .312f, lit, -.044f),
            (.46f, .157f, .176f, blue, -.04f));
        // Amber wraparound faceplate with broad bands of reflected light.
        Shell(new V(0, .038f, 0), Forward, 12, .53f,
            (.165f, .505f, .254f, navy, 0),
            (.316f, .484f, .227f, dark, 0),
            (.404f, .432f, .206f, ink, 0),
            (.472f, .373f, .182f, bronze, 0),
            (.534f, .259f, .149f, amber, 0),
            (.555f, .145f, .124f, gold, 0));
        Box(.063f, .125f, .557f, .153f, .023f, .013f, glint);
        Box(0, .262f, .35f, .86f, .084f, .293f, blue, 0, .55f, 6);
        Box(0, .343f, .291f, .26f, .11f, .347f, lit, 0, .45f, 23);
        foreach (var s in new[] { -1, 1 })
        {
            Disk(new V(s * .485f, -.02f, -.028f), V.right, .209f, .14f, navy, 8);
            Disk(new V(s * .562f, -.02f, -.028f), V.right, .151f, .052f, steel, 8);
            Disk(new V(s * .59f, -.02f, -.028f), V.right, .084f, .026f, dark, 8);
            Box(s * .323f, -.197f, .326f, .208f, .279f, .241f, blue, -s * 34, .42f);
            Box(s * .27f, -.229f, .451f, .065f, .169f, .042f, silver, -s * 34);
        }
        Box(0, -.303f, .306f, .44f, .219f, .303f, lit, 0, .45f, -12);
        Box(0, -.268f, .462f, .248f, .102f, .049f, dark);
        for (int i = -1; i <= 1; i++)
            Box(i * .062f, -.268f, .49f, .024f, .068f, .018f, steel);
    }

    void CameraHead()
    {
        // Gimballed camera drum with a stepped lens barrel and asymmetric catchlight.
        Shell(V.zero, Forward, 12, .87f,
            (-.448f, .209f, .209f, navy, 0),
            (-.322f, .365f, .355f, blue, 0),
            (-.137f, .44f, .421f, lit, 0),
            (.17f, .44f, .421f, lit, 0),
            (.286f, .374f, .374f, blue, 0));
        foreach (var s in new[] { -1, 1 })
        {
            Disk(new V(s * .447f, 0, -.033f), V.right, .18f, .115f, dark, 10);
            Disk(new V(s * .507f, 0, -.033f), V.right, .119f, .045f, silver, 10);
            Box(s * .521f, .125f, -.147f, .079f, .361f, .146f, lit, -s * 12, .36f, -36);
            Box(s * .557f, .283f, -.261f, .076f, .085f, .144f, ice, -s * 12, .38f, -36);
        }
        void Layer(float z, float r, float d, int color) =>
            Disk(new V(0, 0, z), V.forward, r, d, color, 16);
        Layer(.288f, .355f, .125f, navy);
        Layer(.36f, .321f, .067f, silver);
        Layer(.402f, .296f, .082f, dark);
        Layer(.445f, .243f, .029f, ink);
        Layer(.465f, .185f, .034f, ice);
        Layer(.489f, .126f, .038f, sky);
        Layer(.511f, .099f, .029f, ink);
        Disk(new V(.068f, .078f, .534f), V.forward, .048f, .016f, white, 8);
        Disk(new V(0, 0, -.442f), V.forward, .157f, .065f, dark);
        Disk(new V(0, 0, -.479f), V.forward, .087f, .023f, ice);
    }
}
