using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CardDefenseGame
{
    private sealed class TerrainMarker
    {
        public Image Surface;
        public RectTransform Pulse;
        public CanvasGroup PulseOpacity;
        public RectTransform Flow;
        public Image FlowImage;
        public float Age;
    }

    private static readonly Color SlowTint = new Color(0.25f, 0.42f, 0.95f);
    private static readonly Color FastTint = new Color(0.04f, 0.76f, 0.55f);
    private static readonly Color WallTint = new Color(0.42f, 0.42f, 0.44f);
    private static readonly Color WallFlash = new Color(1f, 0.72f, 0.35f);
    private readonly WaveTerrain waveTerrain = new WaveTerrain();
    private RectTransform terrainLayer;
    private TerrainMarker slowMarker;
    private TerrainMarker fastMarker;
    private readonly List<TerrainMarker> wallMarkers = new List<TerrainMarker>(2);

    private void ResetWaveTerrain()
    {
        ClearWaveTerrain();
        CanvasCardThrow second = cardSlots.Count == 2 ? cardSlots[1].Controller : null;
        waveTerrain.BeginWave(wave, PlayField.rect.size, cardThrow.Position, GetCardRadius(cardThrow),
            second?.Position, second == null ? 0f : GetCardRadius(second));
        if (!waveTerrain.SlowZone.HasValue) return;

        terrainLayer = CreateRect("Wave Terrain", PlayField, Vector2.zero, Vector2.zero);
        terrainLayer.SetSiblingIndex(enemyLayer.GetSiblingIndex());
        slowMarker = MakeTerrainMarker(waveTerrain.SlowZone.Value, "감속", SlowTint);
        fastMarker = MakeTerrainMarker(waveTerrain.FastZone.Value, "가속", FastTint);
        for (int i = 0; i < waveTerrain.WallCount; i++)
        {
            Rect bounds = waveTerrain.GetWall(i);
            wallMarkers.Add(MakeTerrainMarker(bounds, "", WallFlash));
            StartCoroutine(Burst(bounds.center, WallFlash, terrainLayer));
        }
        if (wallMarkers.Count == 0) return;
        audioSource.PlayOneShot(bounceSound, bounceVolume * 0.7f);
        Shake(5f, 0.17f);
    }

    private static float GetCardRadius(CanvasCardThrow controller) =>
        Vector2.Scale(controller.CardRect.rect.size, controller.CardRect.localScale).magnitude * 0.5f;

    private void OnCardTunneled(Vector2 wallPosition) =>
        ShowPopup("양자 터널링", wallPosition + Vector2.up * 14f, new Color(0.34f, 0.38f, 0.95f));

    private TerrainMarker MakeTerrainMarker(Rect bounds, string label, Color tint)
    {
        bool wall = label.Length == 0;
        RectTransform rect = CreateRect(wall ? "Gray Wall" : label, terrainLayer, bounds.size, bounds.center);
        Image surface = rect.gameObject.AddComponent<Image>();
        surface.color = wall ? Color.Lerp(WallTint, WallFlash, 0.72f) : WithAlpha(tint, 0.4f);
        surface.raycastTarget = false;
        AddTerrainBorder(rect, wall ? new Color(0.24f, 0.24f, 0.25f) : WithAlpha(tint, 0.68f));

        var marker = new TerrainMarker { Surface = surface };
        if (!wall)
        {
            Text text = MakeText(label, rect, 24, Color.Lerp(tint, Color.black, 0.43f), TextAnchor.MiddleCenter);
            text.fontStyle = FontStyle.Bold;
            marker.Flow = CreateRect("Speed Scan", rect, new Vector2(bounds.width - 14f, 3f), Vector2.zero);
            marker.FlowImage = marker.Flow.gameObject.AddComponent<Image>();
            marker.FlowImage.raycastTarget = false;
            marker.FlowImage.color = WithAlpha(tint, 0f);
            StartCoroutine(Burst(bounds.center, tint, terrainLayer));
        }

        marker.Pulse = CreateRect("Spawn Pulse", rect, bounds.size, Vector2.zero);
        marker.PulseOpacity = marker.Pulse.gameObject.AddComponent<CanvasGroup>();
        marker.PulseOpacity.blocksRaycasts = false;
        marker.PulseOpacity.interactable = false;
        AddTerrainBorder(marker.Pulse, tint);
        return marker;
    }

    private static void AddTerrainBorder(RectTransform parent, Color tint)
    {
        const float thickness = 2f;
        for (int i = 0; i < 4; i++)
        {
            bool horizontal = i < 2;
            float sign = (i & 1) == 0 ? -1f : 1f;
            Image edge = CreateRect("Edge", parent, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
            RectTransform rect = edge.rectTransform;
            Vector2 anchor = horizontal ? new Vector2(0f, (sign + 1f) * 0.5f)
                : new Vector2((sign + 1f) * 0.5f, 0f);
            rect.anchorMin = anchor;
            rect.anchorMax = horizontal ? new Vector2(1f, anchor.y) : new Vector2(anchor.x, 1f);
            rect.pivot = horizontal ? new Vector2(0.5f, anchor.y) : new Vector2(anchor.x, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = horizontal ? new Vector2(0f, thickness) : new Vector2(thickness, 0f);
            edge.color = tint;
            edge.raycastTarget = false;
        }
    }

    private void UpdateWaveTerrain()
    {
        if (terrainLayer == null) return;
        AnimateTerrainMarker(slowMarker, SlowTint, -1f);
        AnimateTerrainMarker(fastMarker, FastTint, 1f);
        for (int i = 0; i < wallMarkers.Count; i++)
            AnimateTerrainMarker(wallMarkers[i], WallFlash, 0f, waveTerrain.GetLastWallHit(i));
    }

    private void AnimateTerrainMarker(TerrainMarker marker, Color tint, float flow,
        float lastWallHit = float.NegativeInfinity)
    {
        marker.Age += Time.unscaledDeltaTime;
        float reveal = 1f - Mathf.Clamp01(marker.Age / 0.23f);
        float pulse = Mathf.Clamp01(marker.Age / 0.55f);
        marker.Pulse.localScale = Vector3.one * Mathf.Lerp(0.86f, 1.19f, pulse);
        marker.PulseOpacity.alpha = (1f - pulse) * (1f - pulse);
        if (flow == 0f)
        {
            float impact = 1f - Mathf.Clamp01((Time.unscaledTime - lastWallHit) / 0.18f);
            marker.Surface.color = Color.Lerp(WallTint, tint, Mathf.Max(reveal * 0.72f, impact * 0.85f));
            return;
        }
        float phase = Mathf.Repeat(marker.Age * 0.8f, 1f);
        marker.Surface.color = WithAlpha(tint, 0.16f + reveal * 0.27f);
        marker.Flow.anchoredPosition = Vector2.up * (phase - 0.5f) * flow *
            (marker.Surface.rectTransform.rect.height - 16f);
        marker.FlowImage.color = WithAlpha(tint, Mathf.Sin(phase * Mathf.PI) * 0.45f);
    }

    private void ResizeWaveTerrain()
    {
        waveTerrain.Resize(PlayField.rect.size);
        if (terrainLayer == null) return;
        ResizeTerrainMarker(slowMarker, waveTerrain.SlowZone.Value);
        ResizeTerrainMarker(fastMarker, waveTerrain.FastZone.Value);
        for (int i = 0; i < wallMarkers.Count; i++)
            ResizeTerrainMarker(wallMarkers[i], waveTerrain.GetWall(i));
    }

    private static void ResizeTerrainMarker(TerrainMarker marker, Rect bounds)
    {
        marker.Surface.rectTransform.anchoredPosition = bounds.center;
        marker.Surface.rectTransform.sizeDelta = bounds.size;
        marker.Pulse.sizeDelta = bounds.size;
        if (marker.Flow != null) marker.Flow.sizeDelta = new Vector2(bounds.width - 14f, 3f);
    }

    private void ClearWaveTerrain()
    {
        waveTerrain.Clear();
        wallMarkers.Clear();
        if (terrainLayer == null) return;
        terrainLayer.gameObject.SetActive(false);
        Destroy(terrainLayer.gameObject);
        terrainLayer = null;
        slowMarker = fastMarker = null;
    }

    private static Color WithAlpha(Color color, float alpha) =>
        new Color(color.r, color.g, color.b, alpha);
}
