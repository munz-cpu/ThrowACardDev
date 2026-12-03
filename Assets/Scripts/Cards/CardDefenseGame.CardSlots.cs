using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CardDefenseGame
{
    private const int SecondCardCost = 10000;
    private const float CardContactCooldown = 1.5f;
    private const float TwoCardEnemyHealthMultiplier = 1.4f;
    private static readonly Upgrade[] MajorBySuit = { Upgrade.Pharah, Upgrade.Taffy, Upgrade.Ana, Upgrade.Creal };

    private sealed class CardSlot
    {
        public int Index;
        public CanvasCardThrow Controller;
        public Suit Suit;
        public Sprite Sprite;
        public int Combo;
        public int WallBounces;
        public int ThrowSequence;
        public int AnaHits;
        public int ParaHits;
        public bool ParaBurstReady;
        public int SerialStacks;
        public float FlightEndTime;
        public float SlowTime;
        public Vector2 PreviousPosition;
        public float PreviousAngle;
        public Action Grabbed, Thrown, Bounced, Clicked;
    }

    private readonly List<CardSlot> cardSlots = new List<CardSlot>(2);
    private CardSlot replacementSlot;
    private Text replacementMarker;
    private float nextCardContactBoost;
    private bool cardsTouching;

    private CardSlot AddCardSlot(CanvasCardThrow controller, Suit suit)
    {
        var slot = new CardSlot { Index = cardSlots.Count, Controller = controller, Suit = suit };
        slot.Grabbed = () => OnGrabbed(slot);
        slot.Thrown = () => OnThrown(slot);
        slot.Bounced = () => OnWallBounced(slot);
        slot.Clicked = () =>
        {
            if (cardSlots.Count == 2 && !gameOver)
            {
                PrepareCard(slot);
                SetReplacementSlot(slot);
            }
        };
        controller.Grabbed += slot.Grabbed;
        controller.Released += OnReleased;
        controller.Thrown += slot.Thrown;
        controller.WallBounced += slot.Bounced;
        controller.Clicked += slot.Clicked;
        cardSlots.Add(slot);
        return slot;
    }

    private void DetachCardSlot(CardSlot slot)
    {
        if (slot.Controller == null) return;
        slot.Controller.Grabbed -= slot.Grabbed;
        slot.Controller.Released -= OnReleased;
        slot.Controller.Thrown -= slot.Thrown;
        slot.Controller.WallBounced -= slot.Bounced;
        slot.Controller.Clicked -= slot.Clicked;
    }

    private bool AnyCardDragging()
    {
        foreach (CardSlot slot in cardSlots)
            if (slot.Controller.IsDragging) return true;
        return false;
    }

    private static bool IsFlyingHeart(CardSlot slot) =>
        slot != null && slot.Suit == Suit.Heart && slot.Controller.IsFlying && !slot.Controller.IsDragging;

    private CardSlot FindFlyingHeart(Vector2 position)
    {
        CardSlot closest = null;
        float distance = float.PositiveInfinity;
        foreach (CardSlot slot in cardSlots)
        {
            if (!IsFlyingHeart(slot)) continue;
            float candidate = (slot.Controller.Position - position).sqrMagnitude;
            if (candidate >= distance) continue;
            distance = candidate;
            closest = slot;
        }
        return closest;
    }

    private int CountMaxedMajors()
    {
        int count = 0;
        foreach (Upgrade upgrade in MajorBySuit)
            if (upgradeLevels[(int)upgrade] >= MaxAbilityLevel) count++;
        return count;
    }

    private void BuySecondCard()
    {
        if (cardSlots.Count != 1 || CountMaxedMajors() < 2 || AnyCardDragging() || !TrySpendCoins(SecondCardCost))
            return;

        Suit current = cardSlots[0].Suit;
        for (int i = 0; i < MajorBySuit.Length; i++)
        {
            if ((Suit)i == current || upgradeLevels[(int)MajorBySuit[i]] < MaxAbilityLevel) continue;
            CardSlot next = AddCardSlot(cardThrow.CreateSecondCard(), (Suit)i);
            CreateSecondComboLabel();
            AddCardOutline(next.Controller.CardImage);
            cardSlots[0].Controller.ClickSelectEnabled = true;
            next.Controller.ClickSelectEnabled = true;
            upgradeLevels[(int)Upgrade.ExtraCard] = 1;
            IncreaseAliveEnemyHealth();
            ConfigureCard(cardSlots[0]);
            PickRandomCard(next);
            PrepareCard(next);
            SetReplacementSlot(null);
            RefreshSkillTree();
            ShowPopup("두 번째 카드 사용 가능!", next.Controller.Position + Vector2.up * 100f,
                new Color(0.36f, 0.39f, 0.93f));
            return;
        }
    }

    private static int GetTwoCardEnemyHealth(int health) => Mathf.CeilToInt(health * TwoCardEnemyHealthMultiplier);

    private void IncreaseAliveEnemyHealth()
    {
        foreach (Enemy enemy in enemies)
        {
            int boostedMaximum = GetTwoCardEnemyHealth(enemy.MaxHealth);
            enemy.Health += boostedMaximum - enemy.MaxHealth;
            enemy.MaxHealth = boostedMaximum;
            UpdateEnemyHealthBar(enemy);
        }
    }

    private void UpdateCardContactBoost()
    {
        if (cardSlots.Count != 2) return;
        CardSlot first = cardSlots[0];
        CardSlot second = cardSlots[1];
        CanvasCardThrow a = first.Controller;
        CanvasCardThrow b = second.Controller;
        bool boostA = a.IsFlying && !a.IsDragging;
        bool boostB = b.IsFlying && !b.IsDragging;
        Vector2 halfA = Vector2.Scale(a.CardRect.rect.size * 0.5f, a.CardRect.localScale);
        Vector2 halfB = Vector2.Scale(b.CardRect.rect.size * 0.5f, b.CardRect.localScale);
        float angleA = a.CardRect.localEulerAngles.z;
        float angleB = b.CardRect.localEulerAngles.z;
        Vector2 separation = b.Position - a.Position;
        bool touchingAtEnd = CardRectanglesOverlap(separation, halfA, halfB, angleA, angleB);

        if (!cardsTouching && (boostA || boostB) && Time.unscaledTime >= nextCardContactBoost)
        {
            Vector2 previousSeparation = second.PreviousPosition - first.PreviousPosition;
            float turn = Mathf.Max(Mathf.Abs(Mathf.DeltaAngle(first.PreviousAngle, angleA)),
                Mathf.Abs(Mathf.DeltaAngle(second.PreviousAngle, angleB)));
            int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(
                (separation - previousSeparation).magnitude / 12f, turn / 7f)), 1, 128);
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                if (!CardRectanglesOverlap(Vector2.Lerp(previousSeparation, separation, t), halfA, halfB,
                    Mathf.LerpAngle(first.PreviousAngle, angleA, t), Mathf.LerpAngle(second.PreviousAngle, angleB, t)))
                    continue;
                nextCardContactBoost = Time.unscaledTime + CardContactCooldown;
                if (boostA) a.BoostFromCardContact();
                if (boostB) b.BoostFromCardContact();
                Vector2 origin = (Vector2.Lerp(first.PreviousPosition, a.Position, t) +
                    Vector2.Lerp(second.PreviousPosition, b.Position, t)) * 0.5f;
                Color spark = new Color(0.42f, 0.51f, 1f);
                StartCoroutine(Burst(origin, spark));
                ShowPopup("스피드 부스트!", origin + Vector2.up * 24f, spark);
                PlayAbilitySound(bounceSound);
                break;
            }
        }
        cardsTouching = touchingAtEnd;
    }

    private static bool CardRectanglesOverlap(Vector2 offset, Vector2 halfA, Vector2 halfB,
        float angleA, float angleB)
    {
        float reach = halfA.magnitude + halfB.magnitude;
        if (offset.sqrMagnitude > reach * reach) return false;
        float a = angleA * Mathf.Deg2Rad;
        float b = angleB * Mathf.Deg2Rad;
        Vector2 rightA = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        Vector2 upA = new Vector2(-rightA.y, rightA.x);
        Vector2 rightB = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
        Vector2 upB = new Vector2(-rightB.y, rightB.x);
        float c = Mathf.Abs(Vector2.Dot(rightA, rightB));
        float s = Mathf.Abs(Vector2.Dot(rightA, upB));
        return Mathf.Abs(Vector2.Dot(offset, rightA)) <= halfA.x + c * halfB.x + s * halfB.y &&
            Mathf.Abs(Vector2.Dot(offset, upA)) <= halfA.y + s * halfB.x + c * halfB.y &&
            Mathf.Abs(Vector2.Dot(offset, rightB)) <= halfB.x + c * halfA.x + s * halfA.y &&
            Mathf.Abs(Vector2.Dot(offset, upB)) <= halfB.y + s * halfA.x + c * halfA.y;
    }

    private void SetReplacementSlot(CardSlot slot)
    {
        replacementSlot = slot;
        if (slot != null && replacementMarker == null)
        {
            replacementMarker = MakeText("아래에서 교체할 카드 선택", PlayField, 20,
                new Color(0.26f, 0.20f, 0.61f), TextAnchor.MiddleCenter);
            replacementMarker.rectTransform.sizeDelta = new Vector2(300f, 32f);
        }
        if (replacementMarker != null) replacementMarker.gameObject.SetActive(slot != null);
        UpdateReplacementMarker();
        if (cardSlots.Count > 0) UpdateSuitCards();
    }

    private void UpdateReplacementMarker()
    {
        if (replacementSlot == null) return;
        CanvasCardThrow controller = replacementSlot.Controller;
        replacementMarker.rectTransform.anchoredPosition = controller.Position +
            Vector2.up * (controller.CardRect.rect.height * 0.5f + 24f);
    }
}
