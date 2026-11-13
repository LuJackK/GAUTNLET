using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Fragsurf.Movement;
using GAUNTLET.Rollback;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class NetcodeTraceTests {
    [Test] public void MovementContractMatchesExistingSerializerAndPreservesRawBits() {
        CollectionAssert.AreEquivalent(WorldMovementSerializer.Fields,
            typeof(TraceMovementState).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name));
        var source = new MoveData { origin = new Vector3(-0f, float.PositiveInfinity, 1.2345678f), coyoteTimer = .072f };
        var copy = TraceMovementState.Copy(source);
        source.coyoteTimer = 3;
        Assert.AreEqual(TraceMovementState.Bits(.072f), copy.coyoteTimer);
        Assert.AreEqual(TraceMovementState.Bits(-0f), copy.origin.x);
        Assert.AreEqual(TraceMovementState.Bits(float.PositiveInfinity), copy.origin.y);
        Assert.AreEqual(TraceMovementState.Bits(1.2345678f), copy.origin.z);
        string json = JsonUtility.ToJson(copy);
        Assert.AreEqual(copy.origin.z, JsonUtility.FromJson<TraceMovementState>(json).origin.z);
    }

    [UnityTest] public IEnumerator WriterExportsDetachedEventsAndFooter() {
        string directory = Path.Combine(Application.temporaryCachePath, "TraceTest-" + Guid.NewGuid().ToString("N"));
        var writer = new TraceBundleWriter(directory, new TraceManifest { session = "test", process = "A" });
        try {
            float until = Time.realtimeSinceStartup + 5;
            while (!writer.Ready && writer.Error == null && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsTrue(writer.Ready, writer.Error);
            writer.Enqueue(new TraceEvent { type = "postTick", sequence = 1, state = TraceMovementState.Copy(new MoveData()) });
            writer.Stop();
            while (!writer.Finished && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsTrue(writer.Finished);
            string[] lines = File.ReadAllLines(Path.Combine(directory, "events.jsonl"));
            Assert.AreEqual(2, lines.Length);
            Assert.AreEqual("postTick", JsonUtility.FromJson<TraceEvent>(lines[0]).type);
            var footer = JsonUtility.FromJson<TraceFooter>(lines[1]);
            Assert.IsTrue(footer.complete);
            Assert.AreEqual(1, footer.written);
        } finally { writer.Stop(); writer.Wait(2000); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
