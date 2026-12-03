using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CardDefenseGame
{
    private const int ExpansionWave = 20;
    private const float ExpandedFieldScale = 1.32f;
    private const float ExpansionDuration = 1.05f;
    private static readonly Color ExpansionTint = new Color(0.39f, 0.59f, 1f);
    private RectTransform arenaRect;
    private RectTransform expansionFrame;
    private Text expansionTitle;
    private Coroutine arenaExpansion;
    private float arenaScale = 1f;
    private float targetArenaScale = 1f;
    private RectTransform PlayField => arenaRect != null ? arenaRect : canvasRect;

    private void CreatePlayField()
    {
        arenaRect = CreateRect("Play Field", canvasRect, canvasRect.rect.size, Vector2.zero);
        arenaRect.SetSiblingIndex(enemyLayer.GetSiblingIndex());
        enemyLayer.SetParent(arenaRect, false);
        coreRect.SetParent(arenaRect, false);
        cardThrow.SetPlayArea(arenaRect);
        if (aimDimmer != null)
        {
            aimDimmer.rectTransform.SetParent(arenaRect, false);
            aimDimmer.rectTransform.SetSiblingIndex(cardThrow.CardRect.GetSiblingIndex());
        }
        effectLayer.SetParent(arenaRect, false);
    }

    private void ResizePlayField()
    {
        if (arenaRect == null) return;
        arenaRect.sizeDelta = canvasRect.rect.size * arenaScale;
        arenaRect.localScale = new Vector3(1f / arenaScale, 1f / arenaScale, 1f);
    }

    private Vector2 GetCardHome(CardSlot slot)
    {
        float spacing = Mathf.Min(105f * arenaScale, PlayField.rect.width * 0.15f);
        float x = cardSlots.Count == 1 ? 0f : (slot.Index == 0 ? -spacing : spacing);
        return new Vector2(x, -PlayField.rect.height * 0.31f);
    }

    private void StartFieldTransition()
    {
        float requestedScale = wave >= ExpansionWave ? ExpandedFieldScale : 1f;
        if (targetArenaScale == requestedScale) return;
        targetArenaScale = requestedScale;
        if (arenaExpansion != null) StopCoroutine(arenaExpansion);
        ClearExpansionVisuals();
        arenaExpansion = StartCoroutine(AnimateFieldSize());
    }

    private IEnumerator AnimateFieldSize()
    {
        float startingScale = arenaScale;
        bool expanding = targetArenaScale > startingScale;
        CanvasGroup flash = null;
        if (expanding)
        {
            Vector2 previousSize = PlayField.rect.size;
            expansionFrame = CreateRect("Expansion Frame", effectLayer, previousSize, Vector2.zero);
            AddTerrainBorder(expansionFrame, ExpansionTint);
            flash = expansionFrame.gameObject.AddComponent<CanvasGroup>();
            flash.blocksRaycasts = false;
            flash.interactable = false;
            expansionTitle = MakeText("필드 확장!", canvasRect, 42, ExpansionTint, TextAnchor.MiddleCenter);
            expansionTitle.fontStyle = FontStyle.Bold;
            expansionTitle.rectTransform.sizeDelta = new Vector2(430f, 80f);
            Outline outline = expansionTitle.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.08f, 0.14f, 0.36f);
            outline.effectDistance = new Vector2(2f, -2f);
            Shake(9f, 0.22f);
        }

        for (float elapsed = 0f; elapsed < ExpansionDuration; elapsed += Time.unscaledDeltaTime)
        {
            float progress = Mathf.Clamp01(elapsed / ExpansionDuration);
            float eased = Mathf.SmoothStep(0f, 1f, progress);
            SetArenaScale(Mathf.Lerp(startingScale, targetArenaScale, eased));
            if (expanding)
            {
                flash.alpha = 0.9f * (1f - Mathf.SmoothStep(0f, 1f, progress));
                expansionFrame.localScale = Vector3.one * Mathf.Lerp(1f, 1.12f, eased);
                expansionTitle.rectTransform.anchoredPosition = Vector2.up * canvasRect.rect.height *
                    Mathf.Lerp(0.13f, 0.19f, eased);
                float pop = 1f - Mathf.Pow(1f - Mathf.Clamp01(progress * 4f), 3f);
                expansionTitle.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.65f, 1.08f, pop);
                expansionTitle.color = WithAlpha(ExpansionTint, 1f - Mathf.InverseLerp(0.64f, 1f, progress));
            }
            yield return null;
        }

        SetArenaScale(targetArenaScale);
        ClearExpansionVisuals();
        arenaExpansion = null;
        nextSpawnTime = Mathf.Max(nextSpawnTime, Time.time + 0.25f);
    }

    private void SetArenaScale(float scale)
    {
        if (arenaScale == scale) return;
        arenaScale = scale;
        ResizePlayField();
        ResizeWaveTerrain();
        foreach (CardSlot slot in cardSlots) slot.Controller.SetHomePosition(GetCardHome(slot));
    }

    private void ClearExpansionVisuals()
    {
        if (expansionFrame != null) Destroy(expansionFrame.gameObject);
        if (expansionTitle != null) Destroy(expansionTitle.gameObject);
        expansionFrame = null;
        expansionTitle = null;
    }
}
