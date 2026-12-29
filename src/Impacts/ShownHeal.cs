// SPDX-License-Identifier: MIT
using Kiln;

namespace MoreSpells;

/// <summary>
/// A heal of a healing spell in one piece, with the game's own number over whoever gets it (0.3.10). Until then the block's flat "heal" gave
/// its number and <c>Combat.Heal</c>, which is silent, added the caster's share: the number said 16 while 40 went in (Aisu9).
///
/// The number is the game's: it shows one for what a program's changeAttributeValue adds to health, which is what a block's "heal" is too. So
/// every player sees it, on a server as well, and what changes the healing somebody receives (Withered) counts as it did.
/// </summary>
internal static class ShownHeal
{
    /// <summary>programs/shown_heal.kimp.</summary>
    internal static readonly Guid Program = new("6d6f7265-7370-656c-8c73-000000000003");
    private const uint ProgramType = 0xd4922d88;   // keen::ImpactProgram

    private static Logger? _log;
    private static bool _saidWhy;

    internal static void Register(Mod mod)
    {
        (_log, _saidWhy) = (mod.Context.Log, false);
        try { Assets.Register(new AssetKey(Program, ProgramType), PropBreaking.Read("shown_heal.bin")); }
        catch (KilnUnavailableException ex) { Silent(ex.Message); }
    }

    /// <summary>Tick thread. Heals <paramref name="target"/> by <paramref name="health"/>; never somebody who has died since the spell reached
    /// them, a heal would raise them (the program looks again when it runs). Where the program can't run the heal still counts, without
    /// a number.</summary>
    internal static void Give(EntityId caster, EntityId target, int health)
    {
        if (health <= 0 || Combat.GetHealth(target) is not { Dead: false }) return;
        if (Start(caster, target, health) is not { } why) return;
        Silent(why);
        Combat.Heal(target, health);
    }

    // Null: it runs, this step or the next. Else why not; then nothing was healed.
    private static string? Start(EntityId caster, EntityId target, int health)
    {
        try
        {
            // one the world doesn't have would start as an entity that does nothing
            if (Abilities.Programs.Info(Abilities.Programs.IdOf(Program)) is null) return "this world doesn't have the mod's program for it";
            if (World.Position(target) is not { } at) return "no place for it";
            var made = Abilities.RunProgram(Program, at, new ImpactOptions
            {
                Root = caster, Tag = "more-spells",
                Configs = new ImpactConfigs { ["Target::value"] = target, ["Heal::amount"] = health },
            });
            return made.IsFaulted ? made.Exception?.InnerException?.Message ?? "it did not start" : null;
        }
        catch (Exception ex) when (ex is KilnUnavailableException or InvalidOperationException or NotSupportedException) { return ex.Message; }
    }

    private static void Silent(string why)
    {
        if (_saidWhy) return;
        _saidWhy = true;
        _log?.Warn($"more-spells: heals show no number here, they count all the same: {why}");
    }
}
