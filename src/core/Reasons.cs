#nullable enable
using System;

namespace XicarusJei;

internal static class Reasons
{
    internal const string Useless="This item does not work", Item="Could not add this item", Preset="This preset does not work";

    internal static FormatException Broken(string detail) => new(Preset,new FormatException(detail));
    internal static string Detail(Exception e) => (e.InnerException??e).Message;

    internal static string Not(string? why) => string.IsNullOrWhiteSpace(why) ? "Not added" : why is Item or Preset ? Item : "Not added. "+why;
}
