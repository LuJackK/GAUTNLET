using Fragsurf.Movement;
using GAUNTLET.UI;
using UnityEngine;

/// <summary>
/// The local player's third-person camera: a rigid over-the-shoulder boom.
///
/// Rotation is exactly <see cref="PlayerAiming.ViewRotation"/> and position is a fixed offset from the
/// player, so there is no damping or lag at any speed. A sphere cast along the boom pulls the camera in
/// front of level geometry, and the player's own model is hidden when the camera ends up too close to it.
/// The field of view widens with the player's speed and eases back as they slow down.
///
/// This is presentation only. The simulation never reads this transform; look angles come from
/// <see cref="PlayerAiming"/>.
/// </summary>
[RequireComponent(typeof(Camera))]
[DefaultExecutionOrder(1000)]
public class PlayerCamera : MonoBehaviour
{
	[Header("References")]
	[Tooltip("Source of the look rotation. Found in the parent hierarchy when left empty.")]
	public PlayerAiming aiming;
	[Tooltip("The transform the camera follows; the player root. Defaults to the PlayerAiming transform.")]
	public Transform target;

	[Header("Framing")]
	[Tooltip("Boom pivot relative to the target, in world axes. The player root sits at the centre of the 2 m collider.")]
	public Vector3 pivotOffset = new Vector3(0f, 0.7f, 0f);
	[Tooltip("Sideways shift of the camera so the player does not cover the middle of the screen. Positive is over the right shoulder.")]
	public float shoulderOffset = 0.6f;
	[Tooltip("Boom length behind the shoulder point when nothing is in the way.")]
	public float distance = 4f;

	[Header("Collision")]
	[Tooltip("Radius of the sphere cast along the boom. Keep it larger than the distance to the near clip plane's corners.")]
	public float collisionRadius = 0.2f;
	[Tooltip("Layers that block the camera. Left empty, it uses the movement collision layers (SurfPhysics.groundLayerMask).")]
	public LayerMask collisionMask;
	[Tooltip("How fast the boom extends again after an obstruction clears, in metres per second. Pulling in is always instant.")]
	public float distanceRecoverSpeed = 12f;

	[Header("Speed FOV")]
	[Tooltip("Degrees added to the camera's field of view at speedFovFullSpeed. Zero turns the effect off. The base field of view is whatever the Camera is set to.")]
	public float speedFovBoost = 15f;
	[Tooltip("Speed in metres per second where the field of view starts to widen. Keep it above sprint speed so ordinary running does not trigger it.")]
	public float speedFovStartSpeed = 13f;
	[Tooltip("Speed in metres per second where the full boost is reached. Faster than this adds nothing more.")]
	public float speedFovFullSpeed = 25f;
	[Tooltip("Seconds for the field of view to widen when speed jumps up.")]
	public float speedFovWidenTime = 0.12f;
	[Tooltip("Seconds for the field of view to ease back when speed drops.")]
	public float speedFovRecoverTime = 0.6f;

	[Header("Body fade")]
	[Tooltip("The player's model is hidden while the boom is shorter than this, so it cannot fill the screen.")]
	public float hideBodyDistance = 0.9f;
	[Tooltip("Renderers hidden by the body fade. Left empty, every mesh under PlayerAiming.bodyTransform is used.")]
	public Renderer[] bodyRenderers;

	private Camera _camera;
	private SurfCharacter _character;
	private float _baseFov;
	private float _fovBoost;
	private float _fovBoostVelocity;
	private float _currentDistance;
	private bool _bodyHidden;

	private void Awake()
	{
		_camera = GetComponent<Camera>();
		// The Camera component holds the tuned field of view; the player's setting (GameSettings) may replace it.
		_baseFov = _camera.fieldOfView;
		GameSettings.AuthoredFieldOfView = _baseFov;

		if (aiming == null)
			aiming = GetComponentInParent<PlayerAiming>();
		if (target == null && aiming != null)
			target = aiming.transform;
		if (target != null)
			_character = target.GetComponentInParent<SurfCharacter>();
		if (collisionMask.value == 0)
			collisionMask = SurfPhysics.groundLayerMask;

		if ((bodyRenderers == null || bodyRenderers.Length == 0) && aiming != null && aiming.bodyTransform != null)
		{
			var found = new System.Collections.Generic.List<Renderer>();
			foreach (Renderer r in aiming.bodyTransform.GetComponentsInChildren<Renderer>(true))
			{
				if (r is SkinnedMeshRenderer || r is MeshRenderer)
					found.Add(r);
			}
			bodyRenderers = found.ToArray();
		}

		_currentDistance = distance;
	}

	private void OnDisable()
	{
		SetBodyHidden(false);

		_fovBoost = 0f;
		_fovBoostVelocity = 0f;
		if (_camera != null)
			_camera.fieldOfView = GameSettings.EffectiveFieldOfView(_baseFov);
	}

	private void LateUpdate()
	{
		// Remote players keep their camera disabled (NetworkedCharacterCameraOwnershipGuard).
		if (_camera == null || !_camera.enabled || aiming == null || target == null)
		{
			SetBodyHidden(false);
			return;
		}

		Quaternion rotation = aiming.ViewRotation;
		// CorrectionOffset: the camera follows the drawn player while a correction is smoothed out.
		Vector3 pivot = target.position + pivotOffset + (_character != null ? _character.CorrectionOffset : Vector3.zero);

		// Step sideways to the shoulder first, so a wall beside the player cannot end up between the two.
		Vector3 shoulder = pivot;
		if (!Mathf.Approximately(shoulderOffset, 0f))
		{
			Vector3 side = rotation * Vector3.right * Mathf.Sign(shoulderOffset);
			shoulder = pivot + side * ClearDistance(pivot, side, Mathf.Abs(shoulderOffset));
		}

		Vector3 back = rotation * Vector3.back;
		float clear = ClearDistance(shoulder, back, distance);

		_currentDistance = clear < _currentDistance
			? clear
			: Mathf.MoveTowards(_currentDistance, clear, distanceRecoverSpeed * Time.deltaTime);

		transform.SetPositionAndRotation(shoulder + back * _currentDistance, rotation);
		SetBodyHidden(_currentDistance < hideBodyDistance);
		UpdateSpeedFov();
	}

	// Widens the field of view with the player's speed, whatever produced it: quick out, slow back in.
	private void UpdateSpeedFov()
	{
		float speed = _character != null && _character.moveData != null
			? _character.moveData.velocity.magnitude
			: 0f;

		float targetBoost = speedFovBoost * Mathf.SmoothStep(0f, 1f,
			Mathf.InverseLerp(speedFovStartSpeed, speedFovFullSpeed, speed));
		float smoothTime = targetBoost > _fovBoost ? speedFovWidenTime : speedFovRecoverTime;

		_fovBoost = Mathf.SmoothDamp(_fovBoost, targetBoost, ref _fovBoostVelocity, Mathf.Max(0.0001f, smoothTime));
		_camera.fieldOfView = GameSettings.EffectiveFieldOfView(_baseFov) + _fovBoost;
	}

	private float ClearDistance(Vector3 origin, Vector3 direction, float maxDistance)
	{
		if (maxDistance <= 0f)
			return 0f;

		return Physics.SphereCast(origin, collisionRadius, direction, out RaycastHit hit, maxDistance,
		                          collisionMask, QueryTriggerInteraction.Ignore)
			? hit.distance
			: maxDistance;
	}

	private void SetBodyHidden(bool hidden)
	{
		if (_bodyHidden == hidden || bodyRenderers == null)
			return;

		_bodyHidden = hidden;
		for (int i = 0; i < bodyRenderers.Length; i++)
		{
			if (bodyRenderers[i] != null)
				bodyRenderers[i].forceRenderingOff = hidden;
		}
	}
}
