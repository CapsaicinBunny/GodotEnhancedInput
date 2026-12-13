using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Follows the input like a mass on a spring: the output is pulled towards the input with a natural
/// <see cref="Frequency"/> and slowed by <see cref="DampingRatio"/> — 1 settles as fast as possible without
/// overshooting, below 1 overshoots and wobbles, above 1 creeps in. Unlike plain smoothing it keeps
/// momentum, which feels right for steering, a camera that leans into turns, or a cursor with weight.
/// Frame-rate independent and stable at any setting and frame length: each step follows the spring's exact motion
/// towards the input of that step. All four components follow their own spring.
/// </summary>
[Tool]
[BuiltInStage("Smoothing", "Follows the input like a mass on a spring.")]
public partial class SpringDamperModifier : InputModifier
{
    /// <summary>The spring's natural frequency in hertz: higher follows faster.</summary>
    [Export(PropertyHint.Range, "0.1,30,0.1,suffix:Hz")] public float Frequency { get; set; } = 4f;

    /// <summary>1 = critically damped (no overshoot), less overshoots, more is sluggish.</summary>
    [Export(PropertyHint.Range, "0,4,0.01")] public float DampingRatio { get; set; } = 1f;

    // Within this of 1 the critically damped motion is used (the other two lose precision as they approach it).
    private const double CriticalBand = 1e-4;

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var m = context.Memory;   // Previous4: position · Samples4[0]: velocity
        m.Samples4 ??= new Vector4[1];
        if (!m.HasPrevious || context.Delta <= 0)
        {
            if (!m.HasPrevious)
            {
                m.Previous4 = value;   // start where the input is, not at zero
                m.Samples4[0] = Vector4.Zero;
                m.HasPrevious = true;
            }
            return m.Previous4;
        }

        // The offset from the input e and the velocity v move as e(t) = A·e0 + B·v0 and v(t) = C·e0 + D·v0.
        Step(Mathf.Tau * (double)Frequency, System.Math.Max(0.0, DampingRatio), context.Delta, out double a, out double b, out double c, out double d);
        var e = m.Previous4 - value;
        var v = m.Samples4[0];
        var x = value + e * (float)a + v * (float)b;
        v = e * (float)c + v * (float)d;
        if (!IsFinite(x) || !IsFinite(v))
        {
            x = value;   // never pass on a broken number: rest at the input
            v = Vector4.Zero;
        }
        m.Previous4 = x;
        m.Samples4[0] = v;
        return x;
    }

    /// <summary>
    /// The exact motion of a damped spring over <paramref name="t"/> seconds (natural frequency <paramref name="omega"/>
    /// in radians per second, damping ratio <paramref name="zeta"/>) as the coefficients of e(t) = a·e0 + b·v0 and
    /// v(t) = c·e0 + d·v0: underdamped, critically damped and overdamped alike.
    /// </summary>
    internal static void Step(double omega, double zeta, double t, out double a, out double b, out double c, out double d)
    {
        if (omega <= 1e-9)
        {
            a = 1; b = t; c = 0; d = 1;   // no spring: it keeps its velocity
            return;
        }
        if (System.Math.Abs(zeta - 1.0) < CriticalBand)
        {
            double k = System.Math.Exp(-omega * t);
            a = k * (1 + omega * t);
            b = k * t;
            c = -k * omega * omega * t;
            d = k * (1 - omega * t);
            return;
        }
        if (zeta < 1.0)
        {
            double wd = omega * System.Math.Sqrt(1 - zeta * zeta);
            double k = System.Math.Exp(-zeta * omega * t);
            double cos = System.Math.Cos(wd * t), sin = System.Math.Sin(wd * t) / wd;
            a = k * (cos + zeta * omega * sin);
            b = k * sin;
            c = -k * omega * omega * sin;
            d = k * (cos - zeta * omega * sin);
            return;
        }
        double root = System.Math.Sqrt(zeta * zeta - 1);
        double r1 = -omega * (zeta - root), r2 = -omega * (zeta + root);   // the slow and the fast decay
        double e1 = System.Math.Exp(r1 * t), e2 = System.Math.Exp(r2 * t), span = r2 - r1;
        a = (r2 * e1 - r1 * e2) / span;
        b = (e2 - e1) / span;
        c = r1 * r2 * (e1 - e2) / span;
        d = (r2 * e2 - r1 * e1) / span;
    }

    [IgnoreMember]
    private static bool IsFinite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
}
