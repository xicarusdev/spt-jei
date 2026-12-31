#nullable enable
using System;

namespace XicarusJei;

// what the player reads when something is wrong that only the log can explain. The detail travels as the inner exception
internal static class Reasons
{
    internal const string Useless = "This item does not work",
        Item = "Could not add this item",
        Preset = "This preset does not work";

    internal static FormatException Broken(string detail) => new(Preset, new FormatException(detail));
    internal static string Detail(Exception e) => (e.InnerException ?? e).Message;

    // one sentence for every give that did not work. The two above stand alone
    internal static string Not(string? why)
        => string.IsNullOrWhiteSpace(why) ? "Not added" : why is Item or Preset ? Item : "Not added. " + why;
}
