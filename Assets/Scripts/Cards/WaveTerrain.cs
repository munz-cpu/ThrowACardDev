using System.Collections.Generic;
using UnityEngine;

internal sealed class WaveTerrain
{
    private const float SlowSpeed = 0.56f;
    private const float FastSpeed = 2.1f;
    private const float ContactGap = 0.12f;
    private const float Epsilon = 0.0001f;
    private const float TunnelSpeed = 3000f;
    private const int MaxWalls = 2;
    private readonly Rect[] walls = new Rect[MaxWalls];
    private readonly float[] wallHitTimes = new float[MaxWalls];
    private readonly Dictionary<float, EnemyRoutes> enemyRoutes = new Dictionary<float, EnemyRoutes>();
    private Vector2 layoutSize;

    public Rect? SlowZone { get; private set; }
    public Rect? FastZone { get; private set; }
    public int WallCount { get; private set; }
    public int LayoutVersion { get; private set; }
    public event System.Action<Vector2> CardTunneled;
    public Rect GetWall(int index) => walls[index];
    public float GetLastWallHit(int index) => wallHitTimes[index];

    public void BeginWave(int wave, Vector2 canvasSize, Vector2 cardPosition, float cardRadius,
        Vector2? secondPosition = null, float secondRadius = 0f)
    {
        Clear();
        layoutSize = canvasSize;
        if (wave <= 10 || canvasSize.x <= 0f || canvasSize.y <= 0f) return;

        int used = 0;
        if (wave > 15)
            for (int column = 0; column < MaxWalls; column++)
                used |= 1 << PlaceWall(column, canvasSize, cardPosition, cardRadius, secondPosition, secondRadius);
        int slow = TakePocket(used);
        SlowZone = Place(slow, new Vector2(0.225f, 0.23f), canvasSize);
        int fast = TakePocket(used | (1 << slow));
        FastZone = Place(fast, new Vector2(0.145f, 0.15f), canvasSize);
    }

    public void Clear()
    {
        SlowZone = FastZone = null;
        WallCount = 0;
        LayoutVersion++;
        enemyRoutes.Clear();
    }

    public void RegisterWallHit(int index) => wallHitTimes[index] = Time.unscaledTime;

    private int PlaceWall(int column, Vector2 canvasSize, Vector2 cardPosition, float cardRadius,
        Vector2? secondPosition, float secondRadius)
    {
        Vector2 size = Random.value < 0.5f
            ? new Vector2(Random.Range(0.15f, 0.20f), Random.Range(0.022f, 0.030f))
            : new Vector2(Random.Range(0.015f, 0.021f), Random.Range(0.18f, 0.25f));
        int pocket = column + Random.Range(0, 2) * 2;
        Rect wall = Place(pocket, size, canvasSize);
        float Clearance(Rect bounds)
        {
            float primary = Mathf.Sqrt(WallDistanceSquared(bounds, cardPosition)) - cardRadius;
            return secondPosition.HasValue
                ? Mathf.Min(primary, Mathf.Sqrt(WallDistanceSquared(bounds, secondPosition.Value)) - secondRadius)
                : primary;
        }
        float clearance = Clearance(wall);
        if (clearance < 8f)
        {
            int otherPocket = pocket ^ 2;
            Rect alternative = Place(otherPocket, size, canvasSize);
            if (Clearance(alternative) > clearance)
            {
                wall = alternative;
                pocket = otherPocket;
            }
        }
        wallHitTimes[WallCount] = float.NegativeInfinity;
        walls[WallCount++] = wall;
        return pocket;
    }

    private static float WallDistanceSquared(Rect wall, Vector2 position) =>
        (position - new Vector2(Mathf.Clamp(position.x, wall.xMin, wall.xMax),
            Mathf.Clamp(position.y, wall.yMin, wall.yMax))).sqrMagnitude;

    public void Resize(Vector2 canvasSize)
    {
        if (layoutSize.x <= 0f || layoutSize.y <= 0f || canvasSize.x <= 0f || canvasSize.y <= 0f)
            return;
        Vector2 scale = new Vector2(canvasSize.x / layoutSize.x, canvasSize.y / layoutSize.y);
        if (SlowZone.HasValue) SlowZone = Scale(SlowZone.Value, scale);
        if (FastZone.HasValue) FastZone = Scale(FastZone.Value, scale);
        for (int i = 0; i < WallCount; i++) walls[i] = Scale(walls[i], scale);
        enemyRoutes.Clear();
        layoutSize = canvasSize;
    }

    public float SpeedAt(Vector2 position)
    {
        if (SlowZone.HasValue && SlowZone.Value.Contains(position)) return SlowSpeed;
        if (FastZone.HasValue && FastZone.Value.Contains(position)) return FastSpeed;
        return 1f;
    }

    public Vector2 AdvanceCard(Vector2 start, Vector2 velocity, float deltaTime)
    {
        Vector2 travel = velocity * deltaTime;
        if (!SlowZone.HasValue || travel.sqrMagnitude <= Epsilon) return start + travel;

        // Integrate travel through the zones so a fast card still feels a zone it crosses in one frame.
        Vector2 longestTravel = travel * FastSpeed;
        Vector2 slow = ZoneInterval(SlowZone.Value, start, longestTravel);
        Vector2 fast = ZoneInterval(FastZone.Value, start, longestTravel);
        float budget = 1f / FastSpeed;
        float progress = 0f;
        if (slow.x <= fast.x)
        {
            AdvanceThrough(slow, SlowSpeed, ref progress, ref budget);
            AdvanceThrough(fast, FastSpeed, ref progress, ref budget);
        }
        else
        {
            AdvanceThrough(fast, FastSpeed, ref progress, ref budget);
            AdvanceThrough(slow, SlowSpeed, ref progress, ref budget);
        }
        return start + longestTravel * Mathf.Min(1f, progress + budget);
    }

    public bool TryCardWall(RectTransform card, float turn, Vector2 start, Vector2 end,
        out Vector2 position, out Vector2 normal, out int wallIndex, out float appliedTurn,
        int ignoredWalls = 0)
    {
        Vector2 half = Vector2.Scale(card.rect.size * 0.5f, card.localScale);
        return TryCardWall(half, card.localEulerAngles.z, turn, start, end,
            out position, out normal, out wallIndex, out appliedTurn, ignoredWalls);
    }

    public bool ResolveFlyingCardWall(RectTransform card, float turn, Vector2 start, Vector2 end,
        Vector2 velocity, ref int ignoredWalls, out Vector2 position, out Vector2 normal,
        out int wallIndex, out float appliedTurn)
    {
        Vector2 half = Vector2.Scale(card.rect.size * 0.5f, card.localScale);
        return ResolveFlyingCardWall(half, card.localEulerAngles.z, turn, start, end, velocity,
            ref ignoredWalls, out position, out normal, out wallIndex, out appliedTurn);
    }

    internal bool ResolveFlyingCardWall(Vector2 half, float angle, float turn, Vector2 start, Vector2 end,
        Vector2 velocity, ref int ignoredWalls, out Vector2 position, out Vector2 normal,
        out int wallIndex, out float appliedTurn)
    {
        while (TryCardWall(half, angle, turn, start, end, out position, out normal, out wallIndex, out appliedTurn,
            ignoredWalls))
        {
            if (velocity.magnitude * SpeedAt(position) < TunnelSpeed || Vector2.Dot(velocity, normal) >= 0f)
                return true;

            ignoredWalls |= 1 << wallIndex;
            Rect wall = walls[wallIndex];
            Vector2 label = new Vector2(Mathf.Clamp(position.x, wall.xMin, wall.xMax),
                Mathf.Clamp(position.y, wall.yMin, wall.yMax));
            RegisterWallHit(wallIndex);
            CardTunneled?.Invoke(label);
        }
        return false;
    }

    internal bool TryCardWall(Vector2 half, float angleDegrees, float turn, Vector2 start, Vector2 end,
        out Vector2 position, out Vector2 normal, out int wallIndex, out float appliedTurn,
        int ignoredWalls = 0)
    {
        position = end;
        normal = Vector2.zero;
        wallIndex = -1;
        appliedTurn = turn;
        if (WallCount == 0) return false;

        Vector2 min = Vector2.Min(start, end) - Vector2.one * half.magnitude;
        Vector2 max = Vector2.Max(start, end) + Vector2.one * half.magnitude;
        Rect travel = new Rect(min, max - min);
        int nearby = 0;
        for (int i = 0; i < WallCount; i++)
            if ((ignoredWalls & (1 << i)) == 0 && travel.Overlaps(WallHitbox(walls[i])))
                nearby |= 1 << i;
        if (nearby == 0) return false;

        int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(turn) / 5f), 1, 24);
        Vector2 previous = start;
        for (int step = 1; step <= steps; step++)
        {
            float progress = (float)step / steps;
            Vector2 next = Vector2.Lerp(start, end, progress);
            float partialTurn = turn * progress;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < WallCount; i++)
            {
                if ((nearby & (1 << i)) == 0 ||
                    !SweepCard(WallHitbox(walls[i]), half, angleDegrees + partialTurn, previous, next,
                        out float entry, out Vector2 contact, out Vector2 face) ||
                    entry >= closest) continue;
                closest = entry;
                wallIndex = i;
                position = contact;
                normal = face;
                appliedTurn = partialTurn;
            }
            if (wallIndex >= 0) return true;
            previous = next;
        }
        return false;
    }

    public int GetOverlappingWalls(RectTransform card, Vector2 position)
    {
        Vector2 half = Vector2.Scale(card.rect.size * 0.5f, card.localScale);
        int overlaps = 0;
        for (int i = 0; i < WallCount; i++)
            if (SweepCard(WallHitbox(walls[i]), half, card.localEulerAngles.z, position, position,
                out _, out _, out _)) overlaps |= 1 << i;
        return overlaps;
    }

    private static bool SweepCard(Rect wall, Vector2 half, float angleDegrees, Vector2 start, Vector2 end,
        out float entry, out Vector2 position, out Vector2 face)
    {
        entry = 0f;
        position = end;
        face = Vector2.zero;
        float angle = angleDegrees * Mathf.Deg2Rad;
        Vector2 right = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Vector2 up = new Vector2(-right.y, right.x);
        Vector2 delta = end - start;
        Vector2 offset = start - wall.center;
        Vector2 wallHalf = wall.size * 0.5f;
        var sweep = new Sweep { Enter = float.NegativeInfinity, Exit = 1f, Depth = float.PositiveInfinity };
        if (!Clip(Vector2.right, wallHalf, half, right, up, offset, delta, ref sweep) ||
            !Clip(Vector2.up, wallHalf, half, right, up, offset, delta, ref sweep)) return false;
        // Card axes refine the time of contact. Only a wall face sets the rebound direction.
        face = sweep.Normal;
        Vector2 escapeFace = sweep.Separation;
        if (!Clip(right, wallHalf, half, right, up, offset, delta, ref sweep) ||
            !Clip(up, wallHalf, half, right, up, offset, delta, ref sweep)) return false;
        if (sweep.Depth > 0f)
        {
            face = escapeFace;
            position = start + sweep.Separation * (sweep.Depth + ContactGap);
            return true;
        }
        if (sweep.Enter < 0f || sweep.Enter > 1f) return false;
        entry = sweep.Enter;
        position = start + delta * entry + sweep.Normal * ContactGap;
        return true;
    }

    public Vector2 EnemyGoal(Vector2 start, float radius)
    {
        return WallCount == 0 ? Vector2.zero : GetEnemyRoutes(radius).NextGoal(start);
    }

    public Vector2 MoveEnemy(Vector2 start, Vector2 end, float radius)
    {
        if (WallCount == 0) return end;
        Rect[] obstacles = GetEnemyRoutes(radius).Obstacles;
        for (int i = 0; i < obstacles.Length; i++)
            if (obstacles[i].Contains(start)) return PushOutside(obstacles[i], start);
        for (int pass = 0; pass < obstacles.Length; pass++)
        {
            Vector2 delta = end - start;
            float closest = float.PositiveInfinity;
            int index = -1;
            for (int i = 0; i < obstacles.Length; i++)
            {
                if (!RayInterval(obstacles[i], start, delta, out float entry, out _) ||
                    entry < 0f || entry > 1f || entry >= closest) continue;
                closest = entry;
                index = i;
            }
            if (index < 0) return end;
            Vector2 hit = start + delta * closest;
            Vector2 outside = PushOutside(obstacles[index], hit);
            Vector2 remainder = end - hit;
            if (Mathf.Abs(outside.x - hit.x) > Mathf.Abs(outside.y - hit.y)) remainder.x = 0f;
            else remainder.y = 0f;
            start = outside;
            end = outside + remainder;
        }
        return start;
    }

    private EnemyRoutes GetEnemyRoutes(float radius)
    {
        if (enemyRoutes.TryGetValue(radius, out EnemyRoutes routes)) return routes;
        routes = new EnemyRoutes(walls, WallCount, radius);
        enemyRoutes.Add(radius, routes);
        return routes;
    }

    private sealed class EnemyRoutes
    {
        public readonly Rect[] Obstacles;
        private readonly Vector2[] corners;
        private readonly float[] distanceToCore;

        public EnemyRoutes(Rect[] walls, int count, float radius)
        {
            Obstacles = new Rect[count];
            corners = new Vector2[count * 4];
            distanceToCore = new float[corners.Length];
            for (int i = 0; i < count; i++)
            {
                Obstacles[i] = Expand(WallHitbox(walls[i]), Vector2.one * (radius + 2f));
                Rect route = Expand(Obstacles[i], Vector2.one * 5f);
                for (int j = 0; j < 4; j++) corners[i * 4 + j] = Corner(route, j);
            }
            for (int i = 0; i < corners.Length; i++)
                distanceToCore[i] = IsClear(corners[i], Vector2.zero) ? corners[i].magnitude : float.PositiveInfinity;

            // Cache shortest routes from the eight corners for each enemy size.
            int visited = 0;
            for (int pass = 0; pass < corners.Length; pass++)
            {
                int nearest = -1;
                float distance = float.PositiveInfinity;
                for (int i = 0; i < corners.Length; i++)
                {
                    if ((visited & (1 << i)) != 0 || distanceToCore[i] >= distance) continue;
                    nearest = i;
                    distance = distanceToCore[i];
                }
                if (nearest < 0) break;
                visited |= 1 << nearest;
                for (int i = 0; i < corners.Length; i++)
                {
                    if ((visited & (1 << i)) != 0 || !IsClear(corners[nearest], corners[i])) continue;
                    float candidate = distance + Vector2.Distance(corners[nearest], corners[i]);
                    if (candidate < distanceToCore[i]) distanceToCore[i] = candidate;
                }
            }
        }

        public Vector2 NextGoal(Vector2 start)
        {
            if (IsClear(start, Vector2.zero)) return Vector2.zero;
            float best = float.PositiveInfinity;
            Vector2 goal = Vector2.zero;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 step = corners[i] - start;
                if (step.sqrMagnitude < 0.01f || !IsClear(start, corners[i])) continue;
                float distance = step.magnitude + distanceToCore[i];
                if (distance >= best) continue;
                best = distance;
                goal = corners[i];
            }
            return goal;
        }

        private bool IsClear(Vector2 start, Vector2 end)
        {
            for (int i = 0; i < Obstacles.Length; i++)
                if (Crosses(Obstacles[i], start, end)) return false;
            return true;
        }
    }

    private static Vector2 PushOutside(Rect wall, Vector2 point)
    {
        float left = Mathf.Abs(point.x - wall.xMin);
        float right = Mathf.Abs(wall.xMax - point.x);
        float bottom = Mathf.Abs(point.y - wall.yMin);
        float top = Mathf.Abs(wall.yMax - point.y);
        float closest = Mathf.Min(Mathf.Min(left, right), Mathf.Min(bottom, top));
        if (closest == left) return new Vector2(wall.xMin - ContactGap, point.y);
        if (closest == right) return new Vector2(wall.xMax + ContactGap, point.y);
        if (closest == bottom) return new Vector2(point.x, wall.yMin - ContactGap);
        return new Vector2(point.x, wall.yMax + ContactGap);
    }

    private static Vector2 Corner(Rect rect, int index) => new Vector2(
        (index & 1) == 0 ? rect.xMin : rect.xMax, (index & 2) == 0 ? rect.yMin : rect.yMax);

    private static bool Crosses(Rect rect, Vector2 start, Vector2 end) =>
        RayInterval(rect, start, end - start, out float entry, out float exit) &&
        exit > Epsilon && entry < 1f - Epsilon;

    private static Vector2 ZoneInterval(Rect rect, Vector2 start, Vector2 delta)
    {
        return RayInterval(rect, start, delta, out float first, out float last)
            ? new Vector2(Mathf.Clamp01(first), Mathf.Clamp01(last)) : Vector2.one;
    }

    private static void AdvanceThrough(Vector2 interval, float speed, ref float progress, ref float budget)
    {
        float clear = Mathf.Min(budget, Mathf.Max(0f, interval.x - progress));
        progress += clear;
        budget -= clear;
        float inside = Mathf.Min(budget * speed, Mathf.Max(0f, interval.y - progress));
        progress += inside;
        budget = Mathf.Max(0f, budget - inside / speed);
    }

    private static bool RayInterval(Rect rect, Vector2 start, Vector2 delta, out float enter, out float exit)
    {
        enter = float.NegativeInfinity;
        exit = float.PositiveInfinity;
        return Slab(start.x - rect.center.x, delta.x, rect.width * 0.5f, ref enter, ref exit) &&
            Slab(start.y - rect.center.y, delta.y, rect.height * 0.5f, ref enter, ref exit);
    }

    private static bool Slab(float start, float delta, float radius, ref float enter, ref float exit)
    {
        if (Mathf.Abs(delta) <= Epsilon) return Mathf.Abs(start) < radius;
        float first = (-radius - start) / delta;
        float last = (radius - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(first, last));
        exit = Mathf.Min(exit, Mathf.Max(first, last));
        return enter <= exit;
    }

    private struct Sweep
    {
        public float Enter, Exit, Depth;
        public Vector2 Normal, Separation;
    }

    private static bool Clip(Vector2 axis, Vector2 wallHalf, Vector2 cardHalf, Vector2 right,
        Vector2 up, Vector2 offset, Vector2 displacement, ref Sweep sweep)
    {
        float radius = Mathf.Abs(axis.x) * wallHalf.x + Mathf.Abs(axis.y) * wallHalf.y +
            Mathf.Abs(Vector2.Dot(right, axis)) * cardHalf.x + Mathf.Abs(Vector2.Dot(up, axis)) * cardHalf.y;
        float start = Vector2.Dot(offset, axis);
        float delta = Vector2.Dot(displacement, axis);
        float depth = radius - Mathf.Abs(start);
        if (depth < sweep.Depth)
        {
            sweep.Depth = depth;
            sweep.Separation = start < 0f || (Mathf.Abs(start) < Epsilon && delta > 0f) ? -axis : axis;
        }
        float previousEnter = sweep.Enter;
        if (!Slab(start, delta, radius, ref sweep.Enter, ref sweep.Exit) || sweep.Exit < 0f) return false;
        if (sweep.Enter > previousEnter) sweep.Normal = delta > 0f ? -axis : axis;
        return true;
    }

    private static int TakePocket(int used)
    {
        int pocket = Random.Range(0, 4);
        while ((used & (1 << pocket)) != 0) pocket = (pocket + 1) % 4;
        return pocket;
    }

    private static Rect Place(int pocket, Vector2 relativeSize, Vector2 canvas)
    {
        Vector2 center = new Vector2(
            ((pocket & 1) == 0 ? -0.26f : 0.26f) + Random.Range(-0.045f, 0.045f),
            ((pocket & 2) == 0 ? -0.19f : 0.19f) + Random.Range(-0.035f, 0.035f));
        Vector2 size = Vector2.Scale(relativeSize, canvas);
        return new Rect(Vector2.Scale(center, canvas) - size * 0.5f, size);
    }

    private static Rect Expand(Rect rect, Vector2 padding) =>
        new Rect(rect.min - padding, rect.size + padding * 2f);

    private static Rect WallHitbox(Rect wall) =>
        Expand(wall, -Vector2.Min(Vector2.one * 5f, wall.size * 0.2f));

    private static Rect Scale(Rect rect, Vector2 scale) =>
        new Rect(Vector2.Scale(rect.min, scale), Vector2.Scale(rect.size, scale));
}
