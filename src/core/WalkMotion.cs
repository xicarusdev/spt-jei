using System;
using System.Numerics;

namespace XicarusJei;

internal sealed class WalkMotion
{
    internal const float Eye = 1.6f, WarpTime = .2f;
    internal Vector3 Feet { get; private set; }
    internal float Yaw { get; private set; }
    internal float Pitch { get; private set; }
    internal bool Warping => warpLeft > 0;
    internal const float StartSpeed = 2.5f, FastBy = 5f, SlowBy = .2f;
    internal const float LeastSpeed = .01f, MostSpeed = 100f;
    internal float Speed { get; private set; } = StartSpeed;
    internal float Fast { private get; set; } = FastBy;
    internal float Slow { private get; set; } = SlowBy;
    internal float Sense { private get; set; } = 1f;
    internal Vector3 Forward => Vector3.Transform(Vector3.UnitZ, View);
    Quaternion View => Quaternion.CreateFromYawPitchRoll(Yaw * MathF.PI / 180, Pitch * MathF.PI / 180, 0);
    Vector3 warpStart, warpTarget;
    float warpLeft;

    internal void Begin(Vector3 feet, float yaw, float pitch)
    {
        Feet = feet;
        Yaw = yaw;
        Pitch = pitch;
        warpLeft = 0;
    }

    internal void Turn(float yaw, float pitch)
    {
        if (!float.IsFinite(yaw) || !float.IsFinite(pitch)) return;
        Yaw = yaw % 360f;
        Pitch = Math.Clamp(pitch, -89.9f, 89.9f);
    }

    internal void Look(float dx, float dy)
    {
        dx *= Sense;
        dy *= Sense;
        Yaw = (Yaw + .15f * dx) % 360f;
        if ((Pitch < -85f && dy > 0) || (Pitch > 80f && dy < 0)) return;
        Pitch = Math.Clamp(Pitch - .15f * dy, -89.9f, 89.9f);
    }

    internal void Adjust(int steps, bool slow) => Pace(Speed * MathF.Pow(slow ? 1.01f : 1.1f, steps));

    internal void Pace(float speed) => Speed = Math.Clamp(speed, LeastSpeed, MostSpeed);

    internal void Warp(Vector3 hit, Vector3 normal)
    {
        warpStart = Feet;
        warpTarget = hit + Eye * (normal - Vector3.UnitY);
        warpLeft = WarpTime;
    }

    internal void Step(float dt, int right, int forward, int up, bool fast, bool slow)
    {
        dt = Math.Clamp(dt, 0, .1f);
        if (Warping)
        {
            warpLeft = MathF.Max(0, warpLeft - dt);
            Feet = Vector3.Lerp(warpStart, warpTarget, 1f - warpLeft / WarpTime);
            return;
        }
        var way = Vector3.Transform(new Vector3(right, 0, forward), View);
        way.Y += up;
        if (way.LengthSquared() > 1e-10f) Feet += Vector3.Normalize(way) * (Speed * (fast ? Fast : slow ? Slow : 1) * dt);
    }
}

internal sealed class WalkWay
{
    readonly Func<bool> get;
    readonly Action<bool> set;
    readonly bool free;
    internal readonly string Name;
    internal WalkWay(string name, bool free, Func<bool> get, Action<bool> set) { Name = name; this.free = free; this.get = get; this.set = set; }
    internal bool Free => get() == free;
    internal bool Ready(out Exception why)
    {
        why = null;
        try { return !Free; }
        catch (Exception ex) { why = ex; return false; }
    }
    internal void Take()
    {
        set(free);
        if (!Free) throw new InvalidOperationException(Name + " does not switch");
    }
    internal void Back()
    {
        if (!Free) return;
        set(!free);
        if (Free) throw new InvalidOperationException(Name + " does not switch back");
    }
}

internal sealed class WalkLease
{
    Action restore, retry;
    internal bool Pending => retry!=null;
    internal void Retry()
    {
        if (retry==null) return;
        retry();
        retry=null;
    }
    internal bool Held => restore != null;
    internal void Acquire(Action enter, Action leave)
    {
        if (Held) throw new InvalidOperationException("Walk already owns this controller");
        Retry();
        restore = leave ?? throw new ArgumentNullException(nameof(leave));
        try { enter(); }
        catch { Release(); throw; }
    }
    internal void Release()
    {
        var leave = restore;
        restore = null;
        if (leave!=null) retry=leave;
        Retry();
    }
}
