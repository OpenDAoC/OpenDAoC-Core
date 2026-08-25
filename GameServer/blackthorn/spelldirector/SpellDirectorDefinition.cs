using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.GS.SpellDirector;

public sealed record SpellDirectorDefinition(
    DirectorVisibility Visibility,
    int Version,
    int RequiredLevel,
    string Key,
    Spell Spell,
    string SourcePath)
{
    public int Id => Spell.ID;
}

public static class SpellDirectorDefinitionExtensions
{
    public static IReadOnlyList<SpellDirectorDefinition> Empty { get; } = System.Array.Empty<SpellDirectorDefinition>();
}
