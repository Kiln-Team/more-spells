// SPDX-License-Identifier: MIT
using System.Threading;
using Kiln;

namespace MoreSpells;

/// <summary>
/// One line in the tooltip of the four healing spells: what the spell heals for this player now, with their staff and their healing bonus
/// (0.3.9). A description can only name the number before both, so it reads the same whatever the player wears (Aisu9: "the values are still
/// fixed"). The line is made of what <see cref="SupportSpells"/> adds to a heal, read the same way, so the two can't disagree. It is what the
/// player has now: an Eternal's own Healer enhancement counts only while that spell is selected, in the heal as in the line.
///
/// Only where this game runs the world (single player, or the host): the staff's level and the healing bonus are the server's to read. A
/// player who joined a server sees the description alone. The tooltip is drawn on the game's main thread and the numbers are read on the
/// world's, so the line shows what was read a moment ago; nothing is read while no such tooltip is open.
/// </summary>
internal static class HealTooltip
{
    /// <summary>A healing spell: its block, its heal before what the caster adds, and whether that is a second of a grove.</summary>
    internal readonly record struct Spell(string Name, int Heal, bool Grove = false);

    internal static readonly Spell[] Spells =
    [
        new("healing-word", SupportSpells.WordHeal),
        new("mass-healing-word", SupportSpells.MassWordHeal),
        new("mass-cure-wounds", SupportSpells.MassCureHeal),
        new("healing-grove", SupportSpells.GroveHealBase, Grove: true),
    ];

    /// <summary>What a caster brings to a heal (<see cref="SupportSpells.CasterOf"/>), in which hosted world and when it was read: another
    /// world's player can have the same id.</summary>
    private sealed record Seen(EntityId Who, uint World, SupportSpells.Caster Caster, long At);

    private const long FreshMs = 250, AskAgainMs = 1000;
    private static volatile Seen? _seen;
    private static long _asked;

    internal static void Register(Mod mod)
    {
        if (!Client.Available || !Client.IsClient) return;   // a dedicated server draws no tooltips
        var (log, scheduler) = (mod.Context.Log, mod.Context.Scheduler);
        try
        {
            foreach (var spell in Spells)
                foreach (var name in new[] { spell.Name, spell.Name + "-eternal" })
                {
                    var last = (Caster: default(SupportSpells.Caster), Lines: (UiTooltipLines?)null);
                    Ui.Tooltip.AddLines(GreaterEvocation.ItemOf(name), (in UiValueContext _, in UiItemView _) =>
                    {
                        if (Now(scheduler) is not { } caster) return UiTooltipLines.None;
                        if (last.Lines is null || last.Caster != caster)
                            last = (caster, UiTooltipLines.With(new TooltipLine(Line(spell, caster), TooltipColor.Positive)));
                        return last.Lines!;
                    }, TooltipPlace.AfterStats);
                }
        }
        catch (Exception ex) when (ex is KilnUnavailableException or InvalidOperationException)
        {
            log.Info($"more-spells: the healing spells' tooltips can't show what they heal now: {ex.Message}");
        }
    }

    // The game's main thread. What the local player brings to a heal, or null: a world hosted elsewhere, or not read yet.
    private static SupportSpells.Caster? Now(Scheduler scheduler)
    {
        var me = Client.LocalPlayer;
        if (me.IsNone || !Client.IsHosting) return null;
        var (world, now) = (Client.ServerWorldSession, Environment.TickCount64);
        var seen = _seen;
        var mine = seen is not null && seen.Who == me && seen.World == world;
        // asked again after a second: a world that closed never answers
        if ((!mine || now - seen!.At >= FreshMs) && now - Interlocked.Read(ref _asked) >= (mine ? FreshMs : AskAgainMs))
        {
            Interlocked.Exchange(ref _asked, now);
            scheduler.Post(() => _seen = new Seen(me, world, SupportSpells.CasterOf(me, heal: false), Environment.TickCount64));
        }
        return mine ? seen!.Caster : null;
    }

    /// <summary>What one heal of <paramref name="spell"/> gives in all, cast by <paramref name="caster"/>.</summary>
    internal static int Heals(Spell spell, SupportSpells.Caster caster) => spell.Heal + (spell.Grove
        ? SupportSpells.GroveExtra(caster.Intelligence, caster.Staff, caster.Bonus)
        : SupportSpells.SpellExtra(spell.Heal, caster.Staff, caster.Bonus));

    internal static string Line(string language, Spell spell, SupportSpells.Caster caster)
    {
        var more = spell.Grove ? SupportSpells.GroveBonus(caster.Intelligence) + caster.Staff / SupportSpells.GroveStaffPart : caster.Staff;
        var bonus = FormattableString.Invariant($"{caster.Bonus:0.##}");
        return Texts.Get(language, spell.Grove ? "tooltip/grove-now" : "tooltip/heal-now", Heals(spell, caster), spell.Heal, more,
            language == Texts.En ? bonus : bonus.Replace('.', ','));     // French and German write 2,92
    }

    private static UiText Line(Spell spell, SupportSpells.Caster caster) => UiText.Of((Texts.En, Line(Texts.En, spell, caster)),
        (Texts.Fr, Line(Texts.Fr, spell, caster)), (Texts.De, Line(Texts.De, spell, caster)));
}
