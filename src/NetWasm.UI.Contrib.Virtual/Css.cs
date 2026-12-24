using System;
using System.Globalization;

namespace NetWasm.UI.Contrib;

/// <summary>Lengths as style text.</summary>
internal static class Css
{
    /// <summary>
    /// <paramref name="px"/> as a CSS length with up to three decimals. Written from two whole numbers:
    /// <c>double.ToString</c> with a format brings all of .NET's number formatting into the app, more code than any
    /// layout here. Always a valid length: NaN is 0, and what no page can be as tall as is cut to a large number.
    /// </summary>
    public static string Px(double px)
    {
        var thousandths = Math.Floor((Math.Abs(px) * 1000) + 0.5);
        var whole = Math.Floor(thousandths / 1000);
        var rest = (int)(thousandths - (whole * 1000));
        var text = ((int)Math.Min(whole, int.MaxValue)).ToString(CultureInfo.InvariantCulture);
        if (rest > 0)
        {
            var decimals = rest % 100 == 0 ? rest / 100 : rest % 10 == 0 ? rest / 10 : rest;
            var zeros = rest >= 100 ? "." : rest >= 10 ? ".0" : ".00";
            text += zeros + decimals.ToString(CultureInfo.InvariantCulture);
        }

        return (px < 0 && thousandths > 0 ? "-" : string.Empty) + text + "px";
    }
}

/// <summary>
/// A length in pixels, for a signal to hold. A <c>Signal&lt;double&gt;</c> can print itself, which brings the
/// formatting of <c>double</c> into the app even if nothing prints one; this prints as <see cref="Css.Px"/> does.
/// </summary>
internal readonly struct Length : IEquatable<Length>
{
    public Length(double px) => Px = px;

    public double Px { get; }

    public bool Equals(Length other) => Px.Equals(other.Px);

    public override string ToString() => Css.Px(Px);
}
