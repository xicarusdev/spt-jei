using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace XicarusJei;

internal enum Defense
{
    Vanilla,
    God,
    LastHit
}

// The optional 2.2.1 port reads four static entries on each hit. Replace the references
// for this raid only. Never invoke a config setter or change the entries owned by F12.
internal sealed class ProtectionBindings
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly MethodInfo CloneEntry = typeof(object).GetMethod("MemberwiseClone", Instance);
    sealed class Binding
    {
        readonly FieldInfo slot;
        readonly object original;
        readonly object neutral;
        object current;
        internal Binding(Type owner, string key, object value)
        {
            slot = owner.GetField(key, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingFieldException(owner.FullName, key);
            original = current = slot.GetValue(null) ?? throw new InvalidOperationException("Port not ready");
            if (slot.IsInitOnly || slot.FieldType != original.GetType())
                throw new InvalidOperationException("Unsupported setting " + key);
            object Copy(object v)
            {
                var entry = CloneEntry.Invoke(original, null);
                var typeValue = entry.GetType();
                var backing = typeValue.GetField("_typedValue", Instance);
                if (backing == null || backing.FieldType != v.GetType())
                    throw new InvalidOperationException("Unsupported setting " + key);
                backing.SetValue(entry, v);
                if (!Equals(typeValue.GetProperty("Value", Instance)?.GetValue(entry), v))
                    throw new InvalidOperationException("Unavailable setting " + key);
                return entry;
            }

            neutral = Copy(value);
        }

        internal bool PreviouslyOn => original.GetType().GetProperty("Value", Instance)?.GetValue(original)is true;

        internal void Set(Defense mode)
        {
            if (!ReferenceEquals(slot.GetValue(null), current))
                throw new InvalidOperationException("Another plugin replaced a protection setting");
            var wanted = neutral;
            if (!ReferenceEquals(current, wanted))
            {
                slot.SetValue(null, wanted);
                current = wanted;
            }
        }

        internal void Restore()
        {
            if (!ReferenceEquals(current, original) && ReferenceEquals(slot.GetValue(null), current))
                slot.SetValue(null, original);
            current = original;
        }
    }

    readonly Binding[] fields;
    // the other mod keeps the player at 1 HP right now. Only read, nothing is replaced for it
    internal static bool KeepsOne(Type port)
    {
        try
        {
            var entry = port?.GetField("Keep1", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
            return entry?.GetType().GetProperty("Value", Instance)?.GetValue(entry)is true;
        }
        catch
        {
            return false;
        }
    }

    internal ProtectionBindings(Type port)
    {
        fields = new[]
        {
            new Binding(port, "Keep1", false),
            new Binding(port, "NoEffects", false),
            new Binding(port, "Percent", 100),
            new Binding(port, "Second", false)
        };
    }

    internal void Apply(Defense mode)
    {
        try
        {
            foreach (var field in fields)
                field.Set(mode);
        }
        catch
        {
            Restore();
            throw;
        }
    }

    internal void Restore()
    {
        Exception first = null;
        foreach (var field in fields)
            try
            {
                field.Restore();
            }
            catch (Exception error)
            {
                first ??= error;
            }

        if (first != null)
            throw first;
    }
}

// Who decides about damage in this raid. Until the player presses the button (or has set a start mode) it is
// whatever else is installed, and nothing of it is touched. At the end everything is given back.
internal sealed class ProtectionTurn(Type port)
{
    ProtectionBindings link;
    internal bool Taken { get; private set; }
    internal Defense Mode { get; private set; }
    // what counts for the player right now, also while another mod decides
    internal Defense Seen => Taken ? Mode : ProtectionBindings.KeepsOne(port) ? Defense.LastHit : Defense.Vanilla;

    // null: leave it to the others
    internal void Start(Defense? first)
    {
        if (first is { } mode)
            Take(mode);
    }

    internal Defense Next()
    {
        var next = ProtectionRules.Next(Seen);
        Take(next);
        return next;
    }

    void Take(Defense mode)
    {
        // All three modes own the decision, even Vanilla. No shared health coefficients.
        if (port != null)
        {
            link ??= new ProtectionBindings(port);
            link.Apply(mode);
        }

        Mode = mode;
        Taken = true;
    }

    // can be called again when it failed: the binding is kept until the old values are back
    internal void End()
    {
        Taken = false;
        Mode = Defense.Vanilla;
        link?.Restore();
        link = null;
    }
}

internal static class ProtectionRules
{
    internal static Defense Next(Defense before) => before switch
    {
        Defense.Vanilla => Defense.God,
        Defense.God => Defense.LastHit,
        _ => Defense.Vanilla
    };
    internal static Defense Effective(Defense active, bool own, bool allow) => allow && own ? active : Defense.Vanilla;
    internal static bool CanDie(Defense active, bool exit) => active == Defense.Vanilla || exit;
    internal static bool CanLose(Defense active, bool vital) => active == Defense.Vanilla || active == Defense.LastHit && !vital;
    internal static float Delta(Defense active, bool vital, float current, float delta)
    {
        if (delta >= 0 || CanLose(active, vital))
            return delta;
        if (active == Defense.God || !float.IsFinite(current) || current <= 1 || !float.IsFinite(delta))
            return 0;
        return Math.Max(1 - current, delta);
    }

    internal static float MaxDamage(Defense active, bool vital, float current, float damage)
        => -Delta(active, vital, current, -damage);
    // what the heal button takes away. By the name of the effect in the game
    internal static bool Wound(string effect)
        => effect is not (null or "Exhaustion" or "Dehydration" or "Encumbered" or "OverEncumbered" or "ChronicStaminaFatigue" or "StaminaZero" or "Endurance" or "HealthBoost" or "DamageModifier" or "HalloweenBuff" or "ImmunityPreventedNegativeEffect");
    internal static float Missing(float current, float maximum)
        => float.IsFinite(current) && float.IsFinite(maximum) && maximum > 0 && current < maximum && current >= 0
            ? maximum - current
            : 0;
}
