# Shared

Small helpers used by gameplay code. The part that matters is `Physics/`: every movement collision query goes through it.

## Contents

- `Physics/Tracer.cs` (`Fragsurf.TraceUtil.Tracer`): swept collider queries.
- `Physics/Trace.cs`: the result struct (`hitCollider`, `planeNormal`, `distance`, `fraction`, `hitPoint`).
- `Extensions/IntExtensions.cs`, `Extensions/VectorExtensions.cs`: bit-flag and vector helpers in the global namespace.

## Tracer

`Tracer.TraceCollider(collider, start, end, layerMask)` sweeps the character's collider and returns the first hit.

- `BoxCollider`: an axis-aligned box cast built from the collider's size, centre and transform scale. Rotation is ignored.
- `CapsuleCollider`: a capsule cast over the full segment from `SurfPhysics.GetCapsulePoints`.
- Any other collider type throws.
- The cast shape is shrunk by 0.01 m and the returned distance is corrected for it. Smaller insets missed touching-floor contacts.
- Triggers are ignored.
- `Trace.startSolid` exists but is never set.

These queries feed the simulation, so their results must be identical on every peer for the same world. Do not read cached `collider.bounds`, and do not add queries whose result depends on frame timing.
