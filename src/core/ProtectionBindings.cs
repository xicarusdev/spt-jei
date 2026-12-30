using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
namespace XicarusJei;

internal enum Defense { Vanilla, God, LastHit }

internal sealed class ProtectionBindings
{
    const BindingFlags Instance = BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly MethodInfo CloneEntry = typeof(object).GetMethod("MemberwiseClone",Instance);
    sealed class Binding
    {
        readonly FieldInfo slot;
        readonly object original;
        readonly object neutral;
        object current;
        internal Binding(Type owner,string key,object value)
        {
            slot=owner.GetField(key,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)
                ?? throw new MissingFieldException(owner.FullName,key);
            original=current=slot.GetValue(null)??throw new InvalidOperationException("Port not ready");
            if (slot.IsInitOnly || slot.FieldType!=original.GetType())
                throw new InvalidOperationException("Unsupported setting " + key);
            object Copy(object v)
            {
                var entry=CloneEntry.Invoke(original,null);
                var t=entry.GetType();
                var backing=t.GetField("_typedValue", Instance);
                if (backing==null || backing.FieldType!=v.GetType()) throw new InvalidOperationException("Unsupported setting "+key);
                backing.SetValue(entry,v);
                if (!Equals(t.GetProperty("Value",Instance)?.GetValue(entry),v)) throw new InvalidOperationException("Unavailable setting "+key);
                return entry;
            }
            neutral=Copy(value);
        }
        internal bool PreviouslyOn => original.GetType().GetProperty("Value", Instance)?.GetValue(original) is true;
        internal void Set(Defense mode)
        {
            if (!ReferenceEquals(slot.GetValue(null),current)) throw new InvalidOperationException("Another plugin replaced a protection setting");
            var wanted=neutral;
            if (!ReferenceEquals(current,wanted)) { slot.SetValue(null,wanted); current=wanted; }
        }
        internal void Restore()
        {
            if (!ReferenceEquals(current,original) && ReferenceEquals(slot.GetValue(null),current)) slot.SetValue(null,original);
            current=original;
        }
    }
    readonly Binding[] fields;
    internal static bool KeepsOne(Type port)
    {
        try
        {
            var entry=port?.GetField("Keep1",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)?.GetValue(null);
            return entry?.GetType().GetProperty("Value",Instance)?.GetValue(entry) is true;
        }
        catch { return false; }
    }
    internal ProtectionBindings(Type port)
    {
        fields=new[]{new Binding(port,"Keep1",false),new Binding(port,"NoEffects",false),
            new Binding(port,"Percent",100),new Binding(port,"Second",false)};
    }
    internal void Apply(Defense mode)
    {
        try { foreach(var field in fields) field.Set(mode); }
        catch { Restore(); throw; }
    }
    internal void Restore()
    {
        Exception first=null;
        foreach(var field in fields)
            try { field.Restore(); }
            catch(Exception e) { first??=e; }
        if (first!=null) throw first;
    }
}

internal sealed class ProtectionTurn(Type port)
{
    ProtectionBindings link;
    internal bool Taken { get; private set; }
    internal Defense Mode { get; private set; }
    internal Defense Seen => Taken ? Mode : ProtectionBindings.KeepsOne(port) ? Defense.LastHit : Defense.Vanilla;
    internal void Start(Defense? first) { if (first is { } mode) Take(mode); }
    internal Defense Next() { var next=ProtectionRules.Next(Seen); Take(next); return next; }
    void Take(Defense mode)
    {
        if (port!=null) { link??=new ProtectionBindings(port); link.Apply(mode); }
        Mode=mode; Taken=true;
    }
    internal void End() { Taken=false; Mode=Defense.Vanilla; link?.Restore(); link=null; }
}

internal static class ProtectionRules
{
    internal static Defense Next(Defense before) =>
        before switch { Defense.Vanilla => Defense.God, Defense.God => Defense.LastHit, _ => Defense.Vanilla };
    internal static Defense Effective(Defense active,bool own,bool allow) => allow && own ? active : Defense.Vanilla;
    internal static bool CanDie(Defense active,bool exit) => active==Defense.Vanilla || exit;
    internal static bool CanLose(Defense active,bool vital) => active==Defense.Vanilla || active==Defense.LastHit && !vital;
    internal static float Delta(Defense active,bool vital,float current,float delta)
    {
        if (delta>=0 || CanLose(active,vital)) return delta;
        if (active==Defense.God || !float.IsFinite(current) || current<=1 || !float.IsFinite(delta)) return 0;
        return Math.Max(1-current,delta);
    }
    internal static float MaxDamage(Defense active,bool vital,float current,float damage) =>
        -Delta(active,vital,current,-damage);
    internal static bool Wound(string effect) => effect is not (null or "Exhaustion" or "Dehydration" or "Encumbered" or "OverEncumbered" or
        "ChronicStaminaFatigue" or "StaminaZero" or "Endurance" or "HealthBoost" or "DamageModifier" or "HalloweenBuff" or "ImmunityPreventedNegativeEffect");
    internal static float Missing(float current,float maximum) =>
        float.IsFinite(current) && float.IsFinite(maximum) && maximum>0 && current<maximum && current>=0 ? maximum-current : 0;
}
