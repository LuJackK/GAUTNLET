using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using Fragsurf.Movement;
using GAUNTLET.UI;
using TMPro;

public class StaminaUI : MonoBehaviour
{
    [Header("References")]
    public SurfCharacter player;
    public NetworkedCharacter networkedPlayer;
    public Transform barContainer;
    public GameObject barPrefab;
    public RectTransform healthContainer;
    public RectTransform staminaContainer;
    public RectTransform parryCooldownContainer;
    public RectTransform meleeCooldownContainer;
    public GameObject healthItemPrefab;
    public Sprite healthItemSprite;
    public Sprite staminaFillSprite;

    [Header("Settings")]
    public bool autoFindPlayer = true;
    public bool autoCreateHud = true;
    public int fallbackMaxHealth = 3;
    public Vector2 barSize = new Vector2(34f, 180f);
    public Vector2 cooldownCircleSize = new Vector2(56f, 56f);
    public float screenSideInset = 42f;
    public float cooldownCircleVerticalOffset = 132f;
    public float healthItemSpacing = 4f;
    public float separatorThickness = 2f;
    public float regenPreviewSeconds = 1f;
    public Color activeColor = new Color(0.25f, 1f, 0.03f, 1f);
    public Color emptyColor = new Color(1, 1, 1, 0.2f);
    public Color healthColor = Color.red;
    public Color healthEmptyColor = new Color(0.35f, 0f, 0f, 0.25f);
    public Color staminaRegenPreviewColor = new Color(0.5f, 1f, 1f, 0.4f);
    public Color parryCooldownColor = new Color(0.45f, 0.88f, 1f, 1f);
    public Color meleeCooldownColor = new Color(1f, 0.42f, 0.08f, 1f);
    public Color silverBorderColor = new Color(0.75f, 0.75f, 0.75f, 1f);
    public Color backgroundColor = new Color(0f, 0f, 0f, 0.45f);
    [Tooltip("Knockback mode: size of the damage percentage, which replaces the health bar.")]
    public float damagePercentFontSize = 64f;
    [Tooltip("Knockback mode: colour of the STUNNED readout under the percentage.")]
    public Color hitstunColor = new Color(1f, 0.82f, 0.25f, 1f);

    private readonly List<Image> _healthImages = new List<Image>();
    private readonly List<Image> _separatorImages = new List<Image>();
    private int _maxStaminaCached = -1;
    private int _maxHealthCached = -1;
    private Image _staminaFillImage;
    private Image _staminaRegenPreviewImage;
    private RectTransform _staminaFillRect;
    private RectTransform _staminaRegenPreviewRect;
    private Image _parryCooldownFillImage;
    private Image _meleeCooldownFillImage;
    private TextMeshProUGUI _damagePercentText;
    private TextMeshProUGUI _hitstunText;
    // The most hitstun ticks seen since the last time the player was free, for the bar's length.
    private int _hitstunLongest;
    private static Sprite _cooldownCircleSprite;
    private static Sprite _cooldownRingSprite;

    void Start()
    {
        ResolvePlayerReferences();
        if (IsPlayerReady())
            RebuildBars();
    }

    void Update()
    {
        ResolvePlayerReferences();

        if (!IsPlayerReady())
            return;

        if (_staminaFillImage == null || _healthImages.Count == 0)
            RebuildBars();

        int currentMax = Mathf.Max(1, Mathf.CeilToInt(player.MaxStamina));
        int currentMaxHealth = ResolveMaxHealth();
        if (currentMax != _maxStaminaCached || currentMaxHealth != _maxHealthCached)
            RebuildBars();

        UpdateHealthItems(ResolveCurrentHealth());
        UpdateDamagePercent();
        UpdateStaminaFill();
        UpdateCooldownCircles();
    }

    // Knockback mode: the exact percentage where the health bar would be. Health mode keeps the
    // health bar and has no percentage.
    private void UpdateDamagePercent()
    {
        bool knockback = networkedPlayer != null && networkedPlayer.IsKnockbackMode;
        if (healthContainer != null && healthContainer.gameObject.activeSelf == knockback)
            healthContainer.gameObject.SetActive(!knockback);

        if (!knockback) {
            if (_damagePercentText != null && _damagePercentText.gameObject.activeSelf)
                _damagePercentText.gameObject.SetActive(false);
            return;
        }

        if (_damagePercentText == null) {
            RectTransform canvasRoot = ResolveCanvasRoot();
            if (canvasRoot == null)
                return;
            GameObject holder = new GameObject("Damage Percent", typeof(RectTransform));
            holder.transform.SetParent(canvasRoot, false);
            RectTransform rect = (RectTransform)holder.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(screenSideInset, 0f);
            rect.sizeDelta = new Vector2(260f, damagePercentFontSize * 1.4f);
            _damagePercentText = CreateHudText(holder.transform, "Text", damagePercentFontSize, TextAlignmentOptions.MidlineLeft, 0f);
            _damagePercentText.fontStyle = FontStyles.Bold;
            _damagePercentText.outlineWidth = 0.2f;
            _damagePercentText.outlineColor = new Color32(0, 0, 0, 255);
        }

        if (!_damagePercentText.gameObject.activeSelf)
            _damagePercentText.gameObject.SetActive(true);
        float percent = networkedPlayer.DamagePercent;
        _damagePercentText.text = DamageHeat.Format(percent);
        _damagePercentText.color = DamageHeat.Evaluate(percent, player.movementConfig.combat.fullHeatPercent);
        UpdateHitstunText();
    }

    // Knockback mode: STUNNED under the percentage while hitstun lasts, from the local player's
    // own (predicted and reconciled) state, with a bar that empties as it runs out.
    private void UpdateHitstunText()
    {
        bool stunned = player.InHitstun;
        if (!stunned)
            _hitstunLongest = 0;
        if (_hitstunText == null) {
            if (!stunned)
                return;
            _hitstunText = CreateHudText(_damagePercentText.transform.parent, "Hitstun", damagePercentFontSize * 0.4f, TextAlignmentOptions.TopLeft, 0f);
            RectTransform rect = _hitstunText.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, damagePercentFontSize * 0.6f);
            _hitstunText.enableAutoSizing = false;
            _hitstunText.textWrappingMode = TextWrappingModes.NoWrap;
            _hitstunText.fontStyle = FontStyles.Bold;
            _hitstunText.outlineWidth = 0.2f;
            _hitstunText.outlineColor = new Color32(0, 0, 0, 255);
            _hitstunText.color = hitstunColor;
        }

        if (_hitstunText.gameObject.activeSelf != stunned)
            _hitstunText.gameObject.SetActive(stunned);
        if (!stunned)
            return;

        int ticks = player.moveData.hitstunTicks;
        if (ticks > _hitstunLongest || _hitstunLongest <= 0)
            _hitstunLongest = ticks;
        int bars = Mathf.Clamp(Mathf.CeilToInt(10f * ticks / Mathf.Max(1, _hitstunLongest)), 0, 10);
        _hitstunText.text = "STUNNED  " + new string('|', bars);
    }

    void RebuildBars()
    {
        EnsureHudContainers();

        if (healthContainer != null) {
            ClearChildren(healthContainer);
            _healthImages.Clear();
        }

        if (staminaContainer != null) {
            ClearChildren(staminaContainer);
            _separatorImages.Clear();
            _staminaFillImage = null;
            _staminaRegenPreviewImage = null;
            _staminaFillRect = null;
            _staminaRegenPreviewRect = null;
        }

        if (parryCooldownContainer != null) {
            ClearChildren(parryCooldownContainer);
            _parryCooldownFillImage = null;
        }

        if (meleeCooldownContainer != null) {
            ClearChildren(meleeCooldownContainer);
            _meleeCooldownFillImage = null;
        }

        if (player == null || player.movementConfig == null)
            return;

        _maxHealthCached = ResolveMaxHealth();
        _maxStaminaCached = Mathf.Max(1, Mathf.CeilToInt(player.MaxStamina));

        BuildHealthItems();
        BuildStaminaBar();
        BuildCooldownCircle(parryCooldownContainer, "Parry Cooldown", parryCooldownColor, out _parryCooldownFillImage);
        BuildCooldownCircle(meleeCooldownContainer, "Melee Cooldown", meleeCooldownColor, out _meleeCooldownFillImage);
        UpdateHealthItems(ResolveCurrentHealth());
        UpdateStaminaFill();
        UpdateCooldownCircles();
    }

    private void ResolvePlayerReferences()
    {
        if (autoFindPlayer && TryResolveOwnedNetworkedPlayer(out NetworkedCharacter ownedPlayer)) {
            if (networkedPlayer != ownedPlayer) {
                networkedPlayer = ownedPlayer;
                player = ownedPlayer.GetComponent<SurfCharacter>();
                _staminaFillImage = null;
            }
            return;
        }

        if (networkedPlayer != null && player == null)
            player = networkedPlayer.GetComponent<SurfCharacter>();

        if (player != null) {
            if (networkedPlayer == null)
                networkedPlayer = player.GetComponent<NetworkedCharacter>();
            return;
        }

        if (!autoFindPlayer)
            return;

        if (HasNetworkedCharacters())
            return;

        SurfCharacter foundPlayer = FindFirstObjectByType<SurfCharacter>();
        if (foundPlayer != null) {
            player = foundPlayer;
            networkedPlayer = foundPlayer.GetComponent<NetworkedCharacter>();
        }
    }

    private bool TryResolveOwnedNetworkedPlayer(out NetworkedCharacter ownedPlayer)
    {
        NetworkedCharacter[] networkedCharacters = FindObjectsByType<NetworkedCharacter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (NetworkedCharacter candidate in networkedCharacters) {
            if (candidate != null && candidate.IsOwner) {
                ownedPlayer = candidate;
                return true;
            }
        }

        ownedPlayer = null;
        return false;
    }

    private bool HasNetworkedCharacters()
    {
        NetworkedCharacter[] networkedCharacters = FindObjectsByType<NetworkedCharacter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (NetworkedCharacter candidate in networkedCharacters) {
            if (candidate != null)
                return true;
        }

        return false;
    }

    private void EnsureHudContainers()
    {
        if (staminaContainer == null && barContainer != null)
            staminaContainer = barContainer as RectTransform;

        if (!autoCreateHud)
            return;

        RectTransform canvasRoot = ResolveCanvasRoot();
        if (canvasRoot == null)
            return;

        if (healthContainer == null)
            healthContainer = EnsureContainer(canvasRoot, "Health Bar", true);

        if (staminaContainer == null)
            staminaContainer = EnsureContainer(canvasRoot, "Stamina Bar", false);
        if (parryCooldownContainer == null)
            parryCooldownContainer = EnsureCooldownContainer(canvasRoot, "Parry Cooldown", true);
        if (meleeCooldownContainer == null)
            meleeCooldownContainer = EnsureCooldownContainer(canvasRoot, "Melee Cooldown", false);
        if (barContainer == null)
            barContainer = staminaContainer;

        ConfigureSideContainer(healthContainer, true);
        ConfigureSideContainer(staminaContainer, false);
        ConfigureCooldownContainer(parryCooldownContainer, true);
        ConfigureCooldownContainer(meleeCooldownContainer, false);
        ConfigureBarFrame(healthContainer);
        ConfigureBarFrame(staminaContainer);
    }

    private RectTransform ResolveCanvasRoot()
    {
        Canvas canvas = GetComponentInChildren<Canvas>();
        if (canvas == null && barContainer != null)
            canvas = barContainer.GetComponentInParent<Canvas>();
        if (canvas == null)
            canvas = GetComponentInParent<Canvas>();

        if (canvas == null) {
            GameObject canvasObject = new GameObject("Vitals Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
        }

        return canvas.transform as RectTransform;
    }

    private RectTransform EnsureContainer(RectTransform canvasRoot, string containerName, bool leftSide)
    {
        Transform existing = canvasRoot.Find(containerName);
        GameObject containerObject = existing != null
            ? existing.gameObject
            : new GameObject(containerName, typeof(RectTransform));

        containerObject.transform.SetParent(canvasRoot, false);
        RectTransform rect = containerObject.GetComponent<RectTransform>();
        ConfigureSideContainer(rect, leftSide);
        return rect;
    }

    private RectTransform EnsureCooldownContainer(RectTransform canvasRoot, string containerName, bool leftSide)
    {
        Transform existing = canvasRoot.Find(containerName);
        GameObject containerObject = existing != null
            ? existing.gameObject
            : new GameObject(containerName, typeof(RectTransform));

        containerObject.transform.SetParent(canvasRoot, false);
        RectTransform rect = containerObject.GetComponent<RectTransform>();
        ConfigureCooldownContainer(rect, leftSide);
        return rect;
    }

    private void ConfigureSideContainer(RectTransform rect, bool leftSide)
    {
        if (rect == null)
            return;

        rect.anchorMin = new Vector2(leftSide ? 0f : 1f, 0.5f);
        rect.anchorMax = new Vector2(leftSide ? 0f : 1f, 0.5f);
        rect.pivot = new Vector2(leftSide ? 0f : 1f, 0.5f);
        rect.anchoredPosition = new Vector2(leftSide ? screenSideInset : -screenSideInset, 0f);
        rect.sizeDelta = barSize;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;

        LayoutGroup layoutGroup = rect.GetComponent<LayoutGroup>();
        if (layoutGroup != null)
            layoutGroup.enabled = false;

        ContentSizeFitter contentSizeFitter = rect.GetComponent<ContentSizeFitter>();
        if (contentSizeFitter != null)
            contentSizeFitter.enabled = false;
    }

    private void ConfigureCooldownContainer(RectTransform rect, bool leftSide)
    {
        if (rect == null)
            return;

        rect.anchorMin = new Vector2(leftSide ? 0f : 1f, 0.5f);
        rect.anchorMax = new Vector2(leftSide ? 0f : 1f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(leftSide ? screenSideInset + (cooldownCircleSize.x * 0.5f) : -screenSideInset - (cooldownCircleSize.x * 0.5f),
                                            -cooldownCircleVerticalOffset);
        rect.sizeDelta = cooldownCircleSize;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;

        LayoutGroup layoutGroup = rect.GetComponent<LayoutGroup>();
        if (layoutGroup != null)
            layoutGroup.enabled = false;

        ContentSizeFitter contentSizeFitter = rect.GetComponent<ContentSizeFitter>();
        if (contentSizeFitter != null)
            contentSizeFitter.enabled = false;
    }

    private void ConfigureBarFrame(RectTransform rect)
    {
        if (rect == null)
            return;

        Image frame = rect.GetComponent<Image>();
        if (frame == null)
            frame = rect.gameObject.AddComponent<Image>();

        frame.color = backgroundColor;
        frame.raycastTarget = false;

        Outline outline = rect.GetComponent<Outline>();
        if (outline == null)
            outline = rect.gameObject.AddComponent<Outline>();

        outline.effectColor = silverBorderColor;
        outline.effectDistance = new Vector2(2f, -2f);
        outline.useGraphicAlpha = false;
    }

    private void BuildHealthItems()
    {
        if (healthContainer == null)
            return;

        int maxHealth = Mathf.Max(1, _maxHealthCached);
        float totalSpacing = Mathf.Max(0, maxHealth - 1) * healthItemSpacing;
        float itemHeight = Mathf.Max(1f, (barSize.y - totalSpacing) / maxHealth);

        for (int i = 0; i < maxHealth; i++) {
            GameObject slotObject = CreateDefaultImageObject("Health Item", healthContainer);
            RectTransform rect = slotObject.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, i * (itemHeight + healthItemSpacing));
            rect.sizeDelta = new Vector2(0f, itemHeight);
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;

            Image slotImage = slotObject.GetComponent<Image>();
            slotImage.color = healthItemPrefab == null ? healthColor : Color.clear;

            GameObject itemObject = slotObject;
            if (healthItemPrefab != null) {
                itemObject = Instantiate(healthItemPrefab, rect);
                RectTransform itemRect = itemObject.GetComponent<RectTransform>();
                if (itemRect != null)
                    StretchToParent(itemRect);
                else {
                    itemObject.transform.localPosition = Vector3.zero;
                    itemObject.transform.localRotation = Quaternion.identity;
                    itemObject.transform.localScale = Vector3.one;
                }
            }

            Image image = healthItemPrefab != null ? ResolveFillImage(itemObject) : slotImage;
            if (image == null)
                image = slotImage;

            if (healthItemSprite != null)
                image.sprite = healthItemSprite;

            image.type = Image.Type.Simple;
            image.color = healthColor;
            image.raycastTarget = false;
            EnsureOutline(slotObject);
            _healthImages.Add(image);
        }
    }

    private void BuildStaminaBar()
    {
        if (staminaContainer == null)
            return;

        Image emptyImage = CreateImage("Empty", staminaContainer, emptyColor);
        StretchToParent(emptyImage.rectTransform);

        _staminaRegenPreviewImage = CreateFilledImage("Regen Preview", staminaContainer, staminaRegenPreviewColor);
        _staminaFillImage = CreateFilledImage("Fill", staminaContainer, activeColor);
        _staminaRegenPreviewRect = _staminaRegenPreviewImage.rectTransform;
        _staminaFillRect = _staminaFillImage.rectTransform;

        if (staminaFillSprite != null) {
            _staminaRegenPreviewImage.sprite = staminaFillSprite;
            _staminaFillImage.sprite = staminaFillSprite;
        } else if (barPrefab != null) {
            Image importedFill = ResolveFillImage(barPrefab);
            if (importedFill != null && importedFill.sprite != null) {
                _staminaRegenPreviewImage.sprite = importedFill.sprite;
                _staminaFillImage.sprite = importedFill.sprite;
            }
        }

        for (int i = 1; i < _maxStaminaCached; i++) {
            Image separator = CreateImage("Stamina Separator", staminaContainer, silverBorderColor);
            RectTransform separatorRect = separator.rectTransform;
            float normalizedPosition = i / (float)_maxStaminaCached;
            separatorRect.anchorMin = new Vector2(0f, normalizedPosition);
            separatorRect.anchorMax = new Vector2(1f, normalizedPosition);
            separatorRect.pivot = new Vector2(0.5f, 0.5f);
            separatorRect.anchoredPosition = Vector2.zero;
            separatorRect.sizeDelta = new Vector2(0f, separatorThickness);
            _separatorImages.Add(separator);
        }
    }

    private void BuildCooldownCircle(RectTransform container, string objectName, Color fillColor, out Image fillImage)
    {
        fillImage = null;
        if (container == null)
            return;

        EnsureCooldownSprites();

        Image background = CreateImage("Background", container, backgroundColor);
        background.sprite = _cooldownCircleSprite;
        background.type = Image.Type.Simple;
        StretchToParent(background.rectTransform);

        fillImage = CreateImage("Fill", container, fillColor);
        fillImage.sprite = _cooldownCircleSprite;
        fillImage.type = Image.Type.Filled;
        fillImage.fillMethod = Image.FillMethod.Radial360;
        fillImage.fillOrigin = (int)Image.Origin360.Top;
        fillImage.fillClockwise = false;
        fillImage.fillAmount = 1f;
        StretchToParent(fillImage.rectTransform);

        Image ring = CreateImage("Ring", container, silverBorderColor);
        ring.sprite = _cooldownRingSprite;
        ring.type = Image.Type.Simple;
        StretchToParent(ring.rectTransform);
        ring.raycastTarget = false;
    }

    private void UpdateHealthItems(int currentHealth)
    {
        currentHealth = Mathf.Clamp(currentHealth, 0, _healthImages.Count);
        for (int i = 0; i < _healthImages.Count; i++) {
            Image image = _healthImages[i];
            if (image == null)
                continue;

            image.color = i < currentHealth ? healthColor : healthEmptyColor;
        }
    }

    private void UpdateStaminaFill()
    {
        if (_staminaFillRect == null || _staminaRegenPreviewRect == null || _staminaRegenPreviewImage == null || player == null || player.movementConfig == null)
            return;

        float maxStamina = Mathf.Max(1f, player.MaxStamina);
        float currentStamina = Mathf.Clamp(player.moveData.stamina, 0f, maxStamina);
        float fillAmount = currentStamina / maxStamina;
        SetVerticalSegment(_staminaFillRect, 0f, fillAmount);

        bool belowMax = currentStamina < maxStamina;
        float previewStamina = belowMax
            ? currentStamina + Mathf.Max(0f, player.StaminaRegenRate) * Mathf.Max(0f, regenPreviewSeconds)
            : currentStamina;
        float previewAmount = Mathf.Clamp01(previewStamina / maxStamina);
        SetVerticalSegment(_staminaRegenPreviewRect, fillAmount, previewAmount);
        _staminaRegenPreviewImage.enabled = belowMax && previewAmount > fillAmount;
    }

    private void UpdateCooldownCircles()
    {
        if (player == null || player.moveData == null || player.movementConfig == null)
            return;

        if (_parryCooldownFillImage != null)
            _parryCooldownFillImage.fillAmount = ResolveCooldownFillAmount(player.moveData.parryCooldownTimer, player.movementConfig.parryCooldown);

        if (_meleeCooldownFillImage != null)
            _meleeCooldownFillImage.fillAmount = ResolveCooldownFillAmount(player.moveData.meleeCooldownTimer, player.movementConfig.heavyMeleeCooldown);
    }

    private int ResolveCurrentHealth()
    {
        if (networkedPlayer != null)
            return networkedPlayer.CurrentHealth;

        return ResolveMaxHealth();
    }

    private int ResolveMaxHealth()
    {
        if (networkedPlayer != null)
            return networkedPlayer.MaxHealth;

        return Mathf.Max(1, fallbackMaxHealth);
    }

    private bool IsPlayerReady()
    {
        return player != null && player.moveData != null && player.movementConfig != null;
    }

    private Image CreateFilledImage(string objectName, RectTransform parent, Color color)
    {
        Image image = CreateImage(objectName, parent, color);
        image.type = Image.Type.Simple;
        StretchToParent(image.rectTransform);
        return image;
    }

    private Image CreateImage(string objectName, RectTransform parent, Color color)
    {
        GameObject imageObject = CreateDefaultImageObject(objectName, parent);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private GameObject CreateDefaultImageObject(string objectName, Transform parent)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        return imageObject;
    }

    private Image ResolveFillImage(GameObject target)
    {
        if (target == null)
            return null;

        Transform fillChild = target.transform.Find("Fill");
        if (fillChild != null && fillChild.TryGetComponent(out Image fillImage))
            return fillImage;

        return target.GetComponentInChildren<Image>(true);
    }

    private void EnsureOutline(GameObject target)
    {
        Outline outline = target.GetComponent<Outline>();
        if (outline == null)
            outline = target.AddComponent<Outline>();

        outline.effectColor = silverBorderColor;
        outline.effectDistance = new Vector2(1f, -1f);
        outline.useGraphicAlpha = false;
    }

    private static float ResolveCooldownFillAmount(float cooldownTimer, float cooldownDuration)
    {
        float clampedDuration = Mathf.Max(0f, cooldownDuration);
        if (clampedDuration <= Mathf.Epsilon)
            return 1f;

        float normalizedRemaining = Mathf.Clamp01(Mathf.Max(0f, cooldownTimer) / clampedDuration);
        return 1f - normalizedRemaining;
    }

    private static void EnsureCooldownSprites()
    {
        if (_cooldownCircleSprite == null)
            _cooldownCircleSprite = CreateCircleSprite(128, 1f, 0f);

        if (_cooldownRingSprite == null)
            _cooldownRingSprite = CreateCircleSprite(128, 1f, 0.84f);
    }

    private static Sprite CreateCircleSprite(int size, float outerRadiusNormalized, float innerRadiusNormalized)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = innerRadiusNormalized > 0f ? "HUD_CooldownRing" : "HUD_CooldownCircle";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;

        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float outerRadius = Mathf.Max(1f, (size * 0.5f) * Mathf.Clamp01(outerRadiusNormalized));
        float innerRadius = outerRadius * Mathf.Clamp01(innerRadiusNormalized);
        Color clear = new Color(1f, 1f, 1f, 0f);
        Color solid = Color.white;

        for (int y = 0; y < size; y++) {
            for (int x = 0; x < size; x++) {
                Vector2 pixelCenter = new Vector2(x, y);
                float distance = Vector2.Distance(pixelCenter, center);
                bool insideOuter = distance <= outerRadius;
                bool outsideInner = distance >= innerRadius;
                texture.SetPixel(x, y, insideOuter && outsideInner ? solid : clear);
            }
        }

        texture.Apply();
        Rect rect = new Rect(0f, 0f, size, size);
        return Sprite.Create(texture, rect, new Vector2(0.5f, 0.5f), size);
    }

    private void StretchToParent(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
    }

    private void SetVerticalSegment(RectTransform rect, float normalizedMin, float normalizedMax)
    {
        normalizedMin = Mathf.Clamp01(normalizedMin);
        normalizedMax = Mathf.Clamp01(Mathf.Max(normalizedMin, normalizedMax));

        rect.anchorMin = new Vector2(0f, normalizedMin);
        rect.anchorMax = new Vector2(1f, normalizedMax);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
    }

    private void ClearChildren(Transform parent)
    {
        if (parent == null)
            return;

        for (int i = parent.childCount - 1; i >= 0; i--) {
            Transform child = parent.GetChild(i);
            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }
    }
}

internal sealed class PlayerVitalsHudBootstrap : MonoBehaviour
{
    private static PlayerVitalsHudBootstrap _instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        if (_instance != null)
            return;

        PlayerVitalsHudBootstrap existing = FindFirstObjectByType<PlayerVitalsHudBootstrap>();
        if (existing != null) {
            _instance = existing;
            return;
        }

        GameObject bootstrapObject = new GameObject("Player Vitals HUD Bootstrap");
        DontDestroyOnLoad(bootstrapObject);
        _instance = bootstrapObject.AddComponent<PlayerVitalsHudBootstrap>();
    }

    private void Update()
    {
        if (FindFirstObjectByType<StaminaUI>() != null)
            return;

        if (FindFirstObjectByType<SurfCharacter>() == null &&
            FindFirstObjectByType<NetworkedCharacter>() == null)
            return;

        GameObject hudObject = new GameObject("Player Vitals HUD");
        hudObject.AddComponent<StaminaUI>();
    }

    // Text that fills its parent, inset left and right (was MenuUi.CreateChildText, from the old uGUI menus).
    private static TextMeshProUGUI CreateHudText(Transform parent, string name, float fontSize,
                                                 TextAlignmentOptions alignment, float sidePadding)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)textObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(sidePadding, 0f);
        rect.offsetMax = new Vector2(-sidePadding, 0f);

        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.alignment = alignment;
        text.color = Color.white;
        text.fontSize = fontSize;
        text.enableAutoSizing = true;
        text.fontSizeMin = Mathf.Min(12f, fontSize);
        text.fontSizeMax = fontSize;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        return text;
    }
}
