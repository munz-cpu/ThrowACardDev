using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CardDefenseGame
{
    private const int ComboMilestone = 30;
    private const int ConfettiCount = 72;
    private static readonly Color[] ConfettiColors =
    {
        new Color(1f, 0.34f, 0.52f), new Color(1f, 0.74f, 0.18f),
        new Color(0.30f, 0.83f, 0.98f), new Color(0.59f, 0.46f, 1f),
        new Color(0.39f, 0.91f, 0.57f)
    };

    private struct Confetti
    {
        public Image Image;
        public Vector2 Origin;
        public Vector2 Velocity;
        public Color Tint;
        public float Spin;
        public float Phase;
    }

    private readonly Confetti[] comboConfetti = new Confetti[ConfettiCount];
    private RectTransform comboCelebration;
    private Text comboCelebrationText;
    private AudioClip comboChime;
    private Coroutine comboAnimation;
    private Text secondComboText;
    private readonly Queue<string> pendingComboCelebrations = new Queue<string>();

    private void RegisterCombo(CardSlot slot)
    {
        slot.Combo++;
        score += 100 + Mathf.Min(slot.Combo, 20) * 10;
        ShowCombo(slot);
        if (slot.Combo % ComboMilestone != 0) return;

        if (comboCelebration == null) CreateComboCelebration();
        pendingComboCelebrations.Enqueue(GetComboLabel(slot) + "!");
        if (comboAnimation == null) comboAnimation = StartCoroutine(PlayComboCelebrations());
    }

    private void CreateSecondComboLabel()
    {
        secondComboText = Instantiate(comboText, comboText.transform.parent);
        secondComboText.gameObject.name = "Second Card Combo";
        Vector2 center = comboText.rectTransform.anchoredPosition;
        comboText.rectTransform.anchoredPosition = center + Vector2.left * 130f;
        secondComboText.rectTransform.anchoredPosition = center + Vector2.right * 130f;
        comboText.fontSize = secondComboText.fontSize = Mathf.Min(comboText.fontSize, 27);
        foreach (CardSlot slot in cardSlots) ShowCombo(slot);
    }

    private string GetComboLabel(CardSlot slot)
    {
        string card = cardSlots.Count == 2 ? (slot.Index + 1) + "번 · " : "";
        return card + slot.Combo + " 콤보";
    }

    private void ShowCombo(CardSlot slot)
    {
        Text label = slot.Index == 0 ? comboText : secondComboText;
        int threshold = cardSlots.Count == 2 ? 1 : 2;
        label.text = slot.Combo >= threshold ? GetComboLabel(slot) : "";
        label.color = slot.Combo >= 5 ? new Color(1f, 0.80f, 0.25f) : Color.black;
        label.transform.localScale = Vector3.one * (1f + Mathf.Min(slot.Combo, 10) * 0.04f);
    }

    private IEnumerator PlayComboCelebrations()
    {
        comboCelebration.gameObject.SetActive(true);
        while (pendingComboCelebrations.Count > 0)
        {
            comboCelebrationText.text = pendingComboCelebrations.Dequeue();
            PlayAbilitySound(comboChime, true);
            Shake(15f, 0.18f);
            yield return AnimateComboCelebration();
        }
        comboCelebration.gameObject.SetActive(false);
        comboAnimation = null;
    }

    private void CreateComboCelebration()
    {
        comboCelebration = CreateRect("Combo Celebration", effectLayer, Vector2.zero, Vector2.zero);
        for (int i = 0; i < comboConfetti.Length; i++)
        {
            RectTransform rect = CreateRect("Confetti", comboCelebration, Vector2.one, Vector2.zero);
            comboConfetti[i].Image = rect.gameObject.AddComponent<Image>();
            comboConfetti[i].Image.raycastTarget = false;
        }

        comboCelebrationText = MakeText("", comboCelebration, 48, new Color(1f, 0.84f, 0.37f),
            TextAnchor.MiddleCenter);
        comboCelebrationText.fontStyle = FontStyle.Bold;
        comboCelebrationText.rectTransform.sizeDelta = new Vector2(400f, 85f);
        Outline outline = comboCelebrationText.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.17f, 0.08f, 0.33f);
        outline.effectDistance = new Vector2(3f, -3f);
        comboChime = MakeComboChime();
    }

    private IEnumerator AnimateComboCelebration()
    {
        Vector2 arena = PlayField.rect.size;
        float baseY = arena.y * 0.19f;
        for (int i = 0; i < comboConfetti.Length; i++)
        {
            Confetti piece = comboConfetti[i];
            float side = i % 2 == 0 ? -1f : 1f;
            piece.Origin = new Vector2(side * arena.x * 0.24f, baseY - 95f);
            piece.Velocity = new Vector2(Random.Range(40f, 400f) * -side, Random.Range(150f, 390f));
            piece.Tint = ConfettiColors[i % ConfettiColors.Length];
            piece.Spin = Random.Range(-840f, 840f);
            piece.Phase = Random.Range(0f, Mathf.PI * 2f);
            piece.Image.rectTransform.sizeDelta = new Vector2(Random.Range(6f, 13f), Random.Range(9f, 18f));
            comboConfetti[i] = piece;
        }

        const float duration = 1.35f;
        float age = 0f;
        while (age < duration)
        {
            float fade = 1f - Mathf.InverseLerp(0.62f, duration, age);
            for (int i = 0; i < comboConfetti.Length; i++)
            {
                Confetti piece = comboConfetti[i];
                RectTransform rect = piece.Image.rectTransform;
                rect.anchoredPosition = piece.Origin + piece.Velocity * age + Vector2.down * (315f * age * age);
                rect.localEulerAngles = new Vector3(0f, 0f, piece.Phase * Mathf.Rad2Deg + piece.Spin * age);
                rect.localScale = new Vector3(0.25f + 0.75f * Mathf.Abs(Mathf.Sin(piece.Phase + age * 14f)), 1f, 1f);
                piece.Image.color = WithAlpha(piece.Tint, fade);
            }
            float pop = Mathf.Clamp01(age / 0.32f);
            float overshoot = 1f + 2.2f * Mathf.Pow(pop - 1f, 3f) + 1.2f * Mathf.Pow(pop - 1f, 2f);
            comboCelebrationText.rectTransform.localScale = Vector3.one * Mathf.LerpUnclamped(0.55f, 1f, overshoot);
            comboCelebrationText.rectTransform.anchoredPosition = new Vector2(0f, baseY + 18f * pop + 20f * (1f - fade));
            comboCelebrationText.color = WithAlpha(comboCelebrationText.color, fade);
            yield return null;
            age += Time.unscaledDeltaTime;
        }
    }

    private static AudioClip MakeComboChime()
    {
        const int sampleRate = 22050;
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        var samples = new float[sampleRate / 3];
        for (int i = 0; i < samples.Length; i++)
        {
            for (int note = 0; note < notes.Length; note++)
            {
                float age = i / (float)sampleRate - note * 0.043f;
                if (age < 0f || age >= 0.18f) continue;
                float envelope = Mathf.Min(age * 100f, 1f) * Mathf.Pow(1f - age / 0.18f, 2f);
                samples[i] += Mathf.Sin(2f * Mathf.PI * notes[note] * age) * envelope * 0.19f;
            }
        }
        AudioClip clip = AudioClip.Create("Combo Chime", samples.Length, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
