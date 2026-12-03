using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public sealed class CanvasCardThrow : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    [Header("씬 참조")]
    [SerializeField] private RectTransform canvasRect;
    [SerializeField] private RectTransform cardRect;
    [SerializeField] private RectTransform shadowRect;
    [SerializeField] private Image shadowImage;
    private RectTransform playArea;
    private RectTransform PlayArea => playArea != null ? playArea : canvasRect;

    [Header("던지기 설정 (초당 캔버스 좌표)")]
    [SerializeField, Min(0f)] private float throwMultiplier = 1.2f;
    [SerializeField, Min(0f)] private float maxSpeed = 2200f;
    [SerializeField, Min(1f)] private float maxGrabDistance = 320f;
    [SerializeField, Min(0f)] private float friction = 0.12f;
    [SerializeField, Range(0f, 1f)] private float bounce = 0.85f;
    [SerializeField, Min(0f)] private float spinSpeed = 900f;
    [SerializeField, Min(0f)] private float flyingGrabPadding = 45f;

    [Header("잡기 범위 표시")]
    [SerializeField] private Sprite grabRangeSprite;
    [SerializeField, Min(0.01f)] private float grabRangeGrowSeconds = 0.25f;
    [SerializeField] private float grabRangeRotationSpeed = 30f;

    [Header("빠른 카드 잔상")]
    [SerializeField, Min(0f)] private float trailMinSpeed = 650f;
    [SerializeField, Min(0.01f)] private float trailSpawnInterval = 0.025f;
    [SerializeField, Min(0.01f)] private float trailLifetime = 0.22f;
    [SerializeField] private Color trailColor = new Color(0.3f, 0.85f, 1f, 0.42f);

    private sealed class TrailGhost
    {
        public RectTransform Rect;
        public Image Image;
        public float Age;
        public bool Active;
    }

    private const int TrailPoolSize = 12;
    private const float GrabRangeStartScale = 0.08f;
    private readonly TrailGhost[] trailGhosts = new TrailGhost[TrailPoolSize];
    private RectTransform grabRangeRect;
    private RectTransform flyingGrabRect;
    private Image grabRangeImage;
    private float grabRangeGrowElapsed;
    private float trailTimer;
    private int nextTrailGhost;

    public event Action Grabbed;
    public event Action Released;
    public event Action Thrown;
    public event Action WallBounced;
    public event Action Clicked;
    internal bool ClickSelectEnabled { get; set; }
    public RectTransform CardRect => cardRect;
    public Image CardImage => cardRect.GetComponent<Image>();
    public Vector2 Position => cardRect.anchoredPosition;
    public Vector2 Velocity => velocity;
    public float Speed => velocity.magnitude * (IsFlying ? terrain?.SpeedAt(Position) ?? 1f : 1f);
    public float TrailMinSpeed => trailMinSpeed;
    public bool IsDragging => dragging;
    public bool IsFlying { get; private set; }
    internal bool HasFastBoost => fastBoosted;
    internal Vector2 EnemyHitHalfSize =>
        Vector2.Scale((cardRect.rect.size + enemyHitSizeOffset) * 0.5f, cardRect.localScale);

    private Vector2 handPosition;
    private Vector2 baseSize;
    private Vector2 enemyHitSizeOffset;
    private float speedMultiplier = 1f;
    private float flightSizeMultiplier = 1f;
    private WaveTerrain terrain;
    private bool fastBoosted;
    private int wallsToClear;
    private int releaseLayoutVersion;
    private int blockedWallSteps;
    private float lastBlockedWallTime;
    private bool pointerMoved;
    private Vector2 pressPosition;

    private Vector2 velocity;
    private Vector2 pointerOffset;
    private Vector2 grabStartPosition;
    private Vector2 dragVelocity;
    private float lastDragTime;
    private float rotationSpeed;
    private bool dragging;
    private float lift;

    private void Awake() => InitializeCard();

    private void InitializeCard()
    {
        if (flyingGrabRect != null) return;
        if (canvasRect == null || cardRect == null || shadowRect == null || shadowImage == null)
        {
            Debug.LogError("CanvasCardThrow의 캔버스, 카드, 그림자 참조를 연결하세요.", this);
            enabled = false;
        }
        else
        {
            handPosition = cardRect.anchoredPosition;
            baseSize = cardRect.sizeDelta;
            CreateTrailPool();
            CreateGrabRange();
            CreateFlyingGrabArea();
            UpdateAppearance();
        }
    }

    private void OnDisable()
    {
        dragging = false;
        if (grabRangeRect != null) grabRangeRect.gameObject.SetActive(false);
        if (flyingGrabRect != null) flyingGrabRect.gameObject.SetActive(false);
        ClearTrail();
    }

    private void Update()
    {
        if (cardRect == null) return;

        if (dragging)
        {
            if (Time.unscaledTime - lastDragTime > 0.1f) dragVelocity = Vector2.zero;
            UpdateGrabRange(Time.unscaledDeltaTime);
        }
        else
        {
            float dt = Time.deltaTime;
            float maxRotationSpeed = spinSpeed * Mathf.Clamp01(Speed / Mathf.Max(1f, trailMinSpeed));
            rotationSpeed = Mathf.Clamp(rotationSpeed, -maxRotationSpeed, maxRotationSpeed);
            Vector2 start = Position;
            if (IsFlying && terrain != null)
                terrain.ApplyFastBoost(start, start, ref velocity, ref fastBoosted);
            Vector2 end = IsFlying && terrain != null
                ? terrain.AdvanceCard(start, velocity, dt) : start + velocity * dt;
            float turn = rotationSpeed * dt;
            int wallIndex = -1;
            Vector2 normal = Vector2.zero;
            if (IsFlying && terrain != null)
            {
                if (releaseLayoutVersion != terrain.LayoutVersion)
                {
                    wallsToClear = 0;
                    blockedWallSteps = 0;
                    releaseLayoutVersion = terrain.LayoutVersion;
                }
                Vector2 intendedEnd = end;
                float intendedTurn = turn;
                terrain.ResolveFlyingCardWall(cardRect, turn, start, end, velocity, ref wallsToClear,
                    out end, out normal, out wallIndex, out turn);
                if ((end - start).sqrMagnitude >= 144f ||
                    Time.unscaledTime - lastBlockedWallTime > 0.13f) blockedWallSteps = 0;
                if (wallIndex >= 0 && (end - start).sqrMagnitude < 144f)
                {
                    blockedWallSteps++;
                    lastBlockedWallTime = Time.unscaledTime;
                }
                if (blockedWallSteps >= 4)
                {
                    // Let a spinning card leave a pinch before its wall collision is armed again.
                    if (velocity.sqrMagnitude < 1600f && normal != Vector2.zero)
                    {
                        velocity = normal * 115f;
                        intendedEnd = start + velocity * dt;
                    }
                    wallsToClear |= 1 << wallIndex;
                    terrain.ResolveFlyingCardWall(cardRect, intendedTurn, start, intendedEnd, velocity,
                        ref wallsToClear, out end, out normal, out wallIndex, out turn);
                    blockedWallSteps = 0;
                }
            }
            cardRect.Rotate(0f, 0f, turn);
            float damping = Mathf.Exp(-friction * dt);
            velocity *= damping;
            rotationSpeed *= damping;
            cardRect.anchoredPosition = end;
            if (wallIndex >= 0)
            {
                float incoming = Vector2.Dot(velocity, normal);
                if (incoming < 0f)
                {
                    velocity = Vector2.Reflect(velocity, normal) * bounce;
                    terrain.RegisterWallHit(wallIndex);
                    WallBounced?.Invoke();
                }
            }
            BounceInsideCanvas();
            if (IsFlying && terrain != null)
                terrain.ApplyFastBoost(start, Position, ref velocity, ref fastBoosted);
            if (wallsToClear != 0)
                wallsToClear &= terrain.GetOverlappingWalls(cardRect, Position);
        }

        lift = Mathf.MoveTowards(lift, dragging ? 1f : 0f, Time.unscaledDeltaTime * 8f);
        UpdateAppearance();
        UpdateTrail(Time.deltaTime);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left ||
            (eventData.pointerCurrentRaycast.gameObject != cardRect.gameObject &&
             eventData.pointerCurrentRaycast.gameObject != flyingGrabRect.gameObject) ||
            !TryGetPointer(eventData, out Vector2 pointer)) return;

        dragging = true;
        fastBoosted = false;
        pressPosition = pointer;
        pointerMoved = false;
        flyingGrabRect.gameObject.SetActive(false);
        velocity = Vector2.zero;
        rotationSpeed = 0f;
        dragVelocity = Vector2.zero;
        pointerOffset = cardRect.anchoredPosition - pointer;
        grabStartPosition = cardRect.anchoredPosition;
        lastDragTime = Time.unscaledTime;
        eventData.useDragThreshold = false;
        ShowGrabRange();
        Grabbed?.Invoke();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!dragging || !TryGetPointer(eventData, out Vector2 pointer)) return;
        pointerMoved |= (pointer - pressPosition).sqrMagnitude >= 64f;

        Vector2 previousPosition = cardRect.anchoredPosition;
        Vector2 offset = Vector2.ClampMagnitude(pointer + pointerOffset - grabStartPosition,
            maxGrabDistance);
        Vector2 limit = GetCanvasLimit();
        Vector2 target = grabStartPosition + offset;
        target = new Vector2(
            Mathf.Clamp(target.x, -limit.x, limit.x),
            Mathf.Clamp(target.y, -limit.y, limit.y));
        cardRect.anchoredPosition = target;
        float elapsed = Time.unscaledTime - lastDragTime;
        Vector2 movement = cardRect.anchoredPosition - previousPosition;
        if (elapsed > 0.001f && movement.sqrMagnitude > 0.01f)
        {
            dragVelocity = Vector2.ClampMagnitude(
                movement / elapsed, maxSpeed);
            lastDragTime = Time.unscaledTime;
        }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (!dragging || eventData.button != PointerEventData.InputButton.Left) return;
        dragging = false;
        grabRangeRect.gameObject.SetActive(false);
        if (Time.unscaledTime - lastDragTime > 0.1f || (ClickSelectEnabled && !pointerMoved))
            dragVelocity = Vector2.zero;
        velocity = Vector2.ClampMagnitude(dragVelocity * throwMultiplier * speedMultiplier, maxSpeed);
        rotationSpeed = velocity.sqrMagnitude > 100f
            ? spinSpeed * (velocity.x >= 0f ? -1f : 1f) : 0f;
        if (velocity.sqrMagnitude > 100f)
        {
            // A card released inside a wall may exit it before that wall can bounce it again.
            wallsToClear = terrain?.GetOverlappingWalls(cardRect, Position) ?? 0;
            releaseLayoutVersion = terrain?.LayoutVersion ?? 0;
            blockedWallSteps = 0;
            IsFlying = true;
            flyingGrabRect.gameObject.SetActive(true);
            Thrown?.Invoke();
        }
        else
        {
            IsFlying = false;
            if (!pointerMoved) Clicked?.Invoke();
        }
        Released?.Invoke();
    }

    public void Configure(float newSpeedMultiplier, float sizeMultiplier, float handY,
        float? enemyHitSizeMultiplier = null)
    {
        Configure(newSpeedMultiplier, sizeMultiplier, new Vector2(0f, handY), enemyHitSizeMultiplier);
    }

    internal void Configure(float newSpeedMultiplier, float sizeMultiplier, Vector2 home,
        float? enemyHitSizeMultiplier = null)
    {
        speedMultiplier = newSpeedMultiplier;
        cardRect.sizeDelta = baseSize * sizeMultiplier;
        enemyHitSizeOffset = baseSize * ((enemyHitSizeMultiplier ?? sizeMultiplier) - sizeMultiplier);
        flyingGrabRect.sizeDelta = cardRect.sizeDelta + Vector2.one * flyingGrabPadding * 2f;
        shadowRect.sizeDelta = cardRect.sizeDelta;
        SetHomePosition(home);
        UpdateAppearance();
    }

    internal void SetHomePosition(Vector2 position)
    {
        handPosition = position;
        if (!IsFlying && !dragging) cardRect.anchoredPosition = handPosition;
    }

    public void SetFlightSizeMultiplier(float multiplier)
    {
        flightSizeMultiplier = Mathf.Max(1f, multiplier);
        UpdateAppearance();
    }

    public void ReturnToHand(Sprite sprite, Color tint)
    {
        dragging = false;
        fastBoosted = false;
        wallsToClear = 0;
        blockedWallSteps = 0;
        grabRangeRect.gameObject.SetActive(false);
        IsFlying = false;
        flightSizeMultiplier = 1f;
        flyingGrabRect.gameObject.SetActive(false);
        velocity = Vector2.zero;
        rotationSpeed = 0f;
        dragVelocity = Vector2.zero;
        cardRect.anchoredPosition = handPosition;
        cardRect.localRotation = Quaternion.identity;
        CardImage.sprite = sprite;
        CardImage.color = tint;
        shadowImage.sprite = sprite;
        lift = 0f;
        ClearTrail();
        UpdateAppearance();
    }

    public void MultiplySpeed(float multiplier)
    {
        velocity = Vector2.ClampMagnitude(velocity * multiplier, Mathf.Max(maxSpeed, velocity.magnitude));
    }

    internal void BoostFromCardContact()
    {
        const float multiplier = 1.45f;
        velocity = Vector2.ClampMagnitude(velocity * multiplier,
            Mathf.Max(velocity.magnitude, maxSpeed * multiplier));
    }

    internal void SetWaveTerrain(WaveTerrain value) => terrain = value;

    internal void SetPlayArea(RectTransform area)
    {
        playArea = area;
        shadowRect.SetParent(area, false);
        foreach (TrailGhost ghost in trailGhosts) ghost.Rect.SetParent(area, false);
        grabRangeRect.SetParent(area, false);
        cardRect.SetParent(area, false);
    }

    internal CanvasCardThrow CreateSecondCard()
    {
        var card = new GameObject("Throwing Card 2", typeof(RectTransform), typeof(Image));
        card.SetActive(false);
        RectTransform rect = (RectTransform)card.transform;
        rect.SetParent(PlayArea, false);
        rect.SetSiblingIndex(cardRect.GetSiblingIndex() + 1);
        rect.anchorMin = cardRect.anchorMin;
        rect.anchorMax = cardRect.anchorMax;
        rect.pivot = cardRect.pivot;
        rect.anchoredPosition = handPosition;
        Image image = card.GetComponent<Image>();
        image.preserveAspect = CardImage.preserveAspect;
        image.material = CardImage.material;
        RectTransform shadow = Instantiate(shadowRect, PlayArea);
        shadow.name = "Card Shadow 2";
        shadow.SetSiblingIndex(shadowRect.GetSiblingIndex() + 1);
        rect.sizeDelta = baseSize;
        var next = card.AddComponent<CanvasCardThrow>();
        next.canvasRect = canvasRect;
        next.playArea = playArea;
        next.cardRect = rect;
        next.shadowRect = shadow;
        next.shadowImage = shadow.GetComponent<Image>();
        next.throwMultiplier = throwMultiplier;
        next.maxSpeed = maxSpeed;
        next.maxGrabDistance = maxGrabDistance;
        next.friction = friction;
        next.bounce = bounce;
        next.spinSpeed = spinSpeed;
        next.flyingGrabPadding = flyingGrabPadding;
        next.grabRangeSprite = grabRangeSprite;
        next.grabRangeGrowSeconds = grabRangeGrowSeconds;
        next.grabRangeRotationSpeed = grabRangeRotationSpeed;
        next.trailMinSpeed = trailMinSpeed;
        next.trailSpawnInterval = trailSpawnInterval;
        next.trailLifetime = trailLifetime;
        next.trailColor = trailColor;
        next.SetWaveTerrain(terrain);
        next.InitializeCard();
        card.SetActive(true);
        return next;
    }

    private bool TryGetPointer(PointerEventData eventData, out Vector2 pointer)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
            PlayArea, eventData.position, eventData.pressEventCamera, out pointer)) return false;
        pointer -= PlayArea.rect.center;
        return true;
    }

    private void CreateGrabRange()
    {
        var rangeObject = new GameObject("Grab Range", typeof(RectTransform), typeof(Image));
        grabRangeRect = rangeObject.GetComponent<RectTransform>();
        grabRangeRect.SetParent(PlayArea, false);
        grabRangeRect.anchorMin = grabRangeRect.anchorMax = new Vector2(0.5f, 0.5f);
        grabRangeRect.sizeDelta = Vector2.one * (maxGrabDistance * 2f);
        grabRangeRect.SetSiblingIndex(cardRect.GetSiblingIndex());
        grabRangeImage = rangeObject.GetComponent<Image>();
        grabRangeImage.sprite = grabRangeSprite;
        grabRangeImage.color = new Color(1f, 1f, 1f, 0.65f);
        grabRangeImage.raycastTarget = false;
        rangeObject.SetActive(false);
    }

    private void CreateFlyingGrabArea()
    {
        var areaObject = new GameObject("Flying Grab Area", typeof(RectTransform), typeof(Image));
        flyingGrabRect = areaObject.GetComponent<RectTransform>();
        flyingGrabRect.SetParent(cardRect, false);
        flyingGrabRect.anchorMin = flyingGrabRect.anchorMax = new Vector2(0.5f, 0.5f);
        flyingGrabRect.sizeDelta = cardRect.sizeDelta + Vector2.one * flyingGrabPadding * 2f;
        Image image = areaObject.GetComponent<Image>();
        image.color = Color.clear;
        image.raycastTarget = true;
        areaObject.SetActive(false);
    }

    private void ShowGrabRange()
    {
        if (grabRangeSprite == null) return;
        grabRangeRect.anchoredPosition = grabStartPosition;
        grabRangeRect.sizeDelta = Vector2.one * (maxGrabDistance * 2f);
        grabRangeGrowElapsed = 0f;
        grabRangeRect.localScale = Vector3.one * GrabRangeStartScale;
        grabRangeRect.localRotation = Quaternion.identity;
        grabRangeImage.sprite = grabRangeSprite;
        grabRangeRect.gameObject.SetActive(true);
    }

    private void UpdateGrabRange(float unscaledDeltaTime)
    {
        if (!grabRangeRect.gameObject.activeSelf) return;
        grabRangeGrowElapsed += unscaledDeltaTime;
        float progress = Mathf.Clamp01(grabRangeGrowElapsed / Mathf.Max(0.01f, grabRangeGrowSeconds));
        float easedProgress = 1f - (1f - progress) * (1f - progress) * (1f - progress);
        float scale = Mathf.Lerp(GrabRangeStartScale, 1f, easedProgress);
        grabRangeRect.localScale = Vector3.one * scale;
        grabRangeRect.Rotate(0f, 0f, grabRangeRotationSpeed * unscaledDeltaTime);
    }

    private void BounceInsideCanvas()
    {
        Vector2 limit = GetCanvasLimit();
        Vector2 pos = cardRect.anchoredPosition;
        bool hitX = Mathf.Abs(pos.x) > limit.x && pos.x * velocity.x > 0f;
        bool hitY = Mathf.Abs(pos.y) > limit.y && pos.y * velocity.y > 0f;
        cardRect.anchoredPosition = new Vector2(Mathf.Clamp(pos.x, -limit.x, limit.x),
            Mathf.Clamp(pos.y, -limit.y, limit.y));
        if (hitX) velocity.x = -velocity.x;
        if (hitY) velocity.y = -velocity.y;
        if (hitX || hitY)
        {
            velocity *= bounce;
            WallBounced?.Invoke();
        }
    }

    private Vector2 GetCanvasLimit()
    {
        float angle = cardRect.localEulerAngles.z * Mathf.Deg2Rad;
        float c = Mathf.Abs(Mathf.Cos(angle));
        float s = Mathf.Abs(Mathf.Sin(angle));
        Vector2 half = cardRect.rect.size * (cardRect.localScale.x * 0.5f);
        Vector2 extent = new Vector2(c * half.x + s * half.y, s * half.x + c * half.y);
        return Vector2.Max(Vector2.zero, PlayArea.rect.size * 0.5f - extent);
    }

    private void UpdateAppearance()
    {
        cardRect.localScale = Vector3.one * ((1f + lift * 0.07f) * flightSizeMultiplier);
        shadowRect.anchoredPosition = cardRect.anchoredPosition + new Vector2(8f + lift * 14f, -10f - lift * 17f);
        shadowRect.localRotation = cardRect.localRotation;
        shadowRect.localScale = Vector3.one * ((1f + lift * 0.035f) * flightSizeMultiplier);
        shadowImage.color = new Color(0f, 0f, 0f, 0.12f + lift * 0.16f);
    }

    private void CreateTrailPool()
    {
        for (int i = 0; i < trailGhosts.Length; i++)
        {
            var obj = new GameObject("Card Trail " + (i + 1), typeof(RectTransform), typeof(Image));
            RectTransform rect = obj.GetComponent<RectTransform>();
            rect.SetParent(PlayArea, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = cardRect.sizeDelta;
            rect.SetSiblingIndex(cardRect.GetSiblingIndex());
            Image image = obj.GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            obj.SetActive(false);
            trailGhosts[i] = new TrailGhost { Rect = rect, Image = image };
        }
    }

    private void UpdateTrail(float dt)
    {
        for (int i = 0; i < trailGhosts.Length; i++)
        {
            TrailGhost ghost = trailGhosts[i];
            if (!ghost.Active) continue;
            ghost.Age += dt;
            if (ghost.Age >= trailLifetime)
            {
                ghost.Active = false;
                ghost.Rect.gameObject.SetActive(false);
                continue;
            }
            Color color = trailColor;
            color.a *= 1f - ghost.Age / trailLifetime;
            ghost.Image.color = color;
        }

        if (!IsFlying || dragging || Speed < trailMinSpeed)
        {
            trailTimer = 0f;
            return;
        }

        trailTimer += dt;
        if (trailTimer < trailSpawnInterval) return;
        trailTimer = 0f;
        TrailGhost next = trailGhosts[nextTrailGhost];
        nextTrailGhost = (nextTrailGhost + 1) % trailGhosts.Length;
        next.Active = true;
        next.Age = 0f;
        next.Rect.sizeDelta = cardRect.sizeDelta;
        next.Rect.anchoredPosition = cardRect.anchoredPosition;
        next.Rect.localRotation = cardRect.localRotation;
        next.Rect.localScale = cardRect.localScale;
        next.Image.sprite = CardImage.sprite;
        next.Image.color = trailColor;
        next.Rect.gameObject.SetActive(true);
    }

    private void ClearTrail()
    {
        trailTimer = 0f;
        for (int i = 0; i < trailGhosts.Length; i++)
        {
            if (trailGhosts[i] == null) continue;
            trailGhosts[i].Active = false;
            trailGhosts[i].Rect.gameObject.SetActive(false);
        }
    }
}
