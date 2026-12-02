using UnityEngine;
using Fragsurf.Movement;
using GAUNTLET.UI;

/// <summary>
/// Owns the local player's look angles. Mouse input goes into <see cref="Yaw"/> and <see cref="Pitch"/>;
/// the simulation input (<c>LocalInputCollector</c>) and the camera (<c>PlayerCamera</c>) both read them
/// from here. Nothing reads look angles back from a camera transform.
/// </summary>
public class PlayerAiming : MonoBehaviour
{
	[Header("References")]
	[Tooltip("Rotated to the look yaw every frame. The character model hangs under this.")]
	public Transform bodyTransform;

	[Header("Sensitivity")]
	public float sensitivityMultiplier = 1f;
	public float horizontalSensitivity = 1f;
	public float verticalSensitivity   = 1f;

	[Header("Restrictions")]
	[Tooltip("Lowest pitch in degrees (looking up is negative).")]
	public float minYRotation = -89f;
	[Tooltip("Highest pitch in degrees (looking down is positive).")]
	public float maxYRotation = 89f;

	[Header("Turn Clamping")]
	[Tooltip("Maximum yaw rate in degrees per second. Zero or negative means unlimited. Nothing in the game sets this; heavy melee limits how fast the lunge turns, not the camera.")]
	public float maxTurnSpeed = -1f;

	[Header("Ownership")]
	[SerializeField] private bool requireLocalAuthority = true;

	[Header("Aimpunch")]
	[Tooltip("bigger number makes the response more damped, smaller is less damped, currently the system will overshoot, with larger damping values it won't")]
	public float punchDamping = 9.0f;

	[Tooltip("bigger number increases the speed at which the view corrects")]
	public float punchSpringConstant = 65.0f;

	[HideInInspector]
	public Vector2 punchAngle;

	[HideInInspector]
	public Vector2 punchAngleVel;

	// The real look rotation without recoil: x is pitch, y is yaw.
	private Vector3 realRotation;
	private NetworkedCharacter _networkedCharacter;

	/// <summary>Look yaw in degrees, without view punch. This is what the simulation uses.</summary>
	public float Yaw => realRotation.y;

	/// <summary>Look pitch in degrees, without view punch. Positive looks down. This is what the simulation uses.</summary>
	public float Pitch => realRotation.x;

	/// <summary>Rotation the camera should render with: the look angles plus view punch.</summary>
	public Quaternion ViewRotation => Quaternion.Euler(realRotation.x + punchAngle.x, realRotation.y + punchAngle.y, 0f);

	private void Awake()
	{
		// Start from wherever the body is facing so an unspawned or offline player does not snap to yaw 0.
		if (bodyTransform != null)
			realRotation.y = bodyTransform.eulerAngles.y;
	}

	private void Start()
	{
		_networkedCharacter = GetComponentInParent<NetworkedCharacter>();

		if (HasLocalPresentationAuthority() && !UIRoot.BlocksGameplay)
		{
			Cursor.lockState = CursorLockMode.Locked;
			Cursor.visible = false;
		}
	}

	private void Update()
	{
		if (!HasLocalPresentationAuthority())
			return;

		if (UIRoot.BlocksGameplay)
			return;

		// Fix pausing
		if (Mathf.Abs(Time.timeScale) <= 0)
			return;

		DecayPunchAngle();

		// The player's own settings (GameSettings) scale the tuned sensitivity; nothing here reaches the simulation but the angles.
		float userSensitivity = GameSettings.MouseSensitivity;
		float invert = GameSettings.InvertLook ? -1f : 1f;
		float xMovement = Input.GetAxisRaw("Mouse X") * horizontalSensitivity * sensitivityMultiplier * userSensitivity;
		float yMovement = -Input.GetAxisRaw("Mouse Y") * verticalSensitivity * sensitivityMultiplier * userSensitivity * invert;

		if (maxTurnSpeed > 0f)
		{
			float maxStep = maxTurnSpeed * Time.deltaTime;
			xMovement = Mathf.Clamp(xMovement, -maxStep, maxStep);
		}

		realRotation.x = Mathf.Clamp(realRotation.x + yMovement, minYRotation, maxYRotation);
		realRotation.y = Mathf.Repeat(realRotation.y + xMovement, 360f);

		ApplyBodyYaw();
	}

	/// <summary>
	/// Sets the look angles directly, for spawns and authoritative corrections. Works while the component is disabled.
	/// </summary>
	public void SetLook(float yaw, float pitch)
	{
		realRotation.x = Mathf.Clamp(NormalizeSignedAngle(pitch), minYRotation, maxYRotation);
		realRotation.y = Mathf.Repeat(yaw, 360f);
		ApplyBodyYaw();
	}

	public void ViewPunch(Vector2 punchAmount)
	{
		// Remove previous recoil.
		punchAngle = Vector2.zero;

		// Recoil go up.
		punchAngleVel -= punchAmount * 20;
	}

	private void ApplyBodyYaw()
	{
		if (bodyTransform != null)
			bodyTransform.eulerAngles = new Vector3(0f, realRotation.y, 0f);
	}

	private void DecayPunchAngle()
	{
		if (punchAngle.sqrMagnitude > 0.001 || punchAngleVel.sqrMagnitude > 0.001)
		{
			punchAngle += punchAngleVel * Time.deltaTime;
			float damping = 1 - (punchDamping * Time.deltaTime);

			if (damping < 0)
				damping = 0;

			punchAngleVel *= damping;

			float springForceMagnitude = punchSpringConstant * Time.deltaTime;
			punchAngleVel -= punchAngle * springForceMagnitude;
		}
		else
		{
			punchAngle    = Vector2.zero;
			punchAngleVel = Vector2.zero;
		}
	}

	private static float NormalizeSignedAngle(float angle)
	{
		angle %= 360f;
		if (angle > 180f)
			angle -= 360f;
		if (angle < -180f)
			angle += 360f;
		return angle;
	}

	private bool HasLocalPresentationAuthority() {
		if (!requireLocalAuthority)
			return true;

		if (_networkedCharacter == null)
			return true;

		if (!_networkedCharacter.IsClientInitialized && !_networkedCharacter.IsServerInitialized)
			return true;

		return _networkedCharacter.IsOwner;
	}
}
