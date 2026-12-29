// SPDX-License-Identifier: MIT
using System.Text.Json;

internal static class GroveVisuals
{
    private static JsonElement Read(string name) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText($"blocks/{name}.json"), new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip });

    public static void RestorationVolumes()
    {
        var effects = Read("restoration").GetProperty("vfx");
        var grove = effects.GetProperty("mending-grove");
        var zone = Read("healing").GetProperty("spells").GetProperty("healing-grove").GetProperty("delivery");
        var seconds = zone.GetProperty("seconds").GetDouble();
        var radius = zone.GetProperty("radius").GetDouble();
        var light = grove.GetProperty("light");
        // the zone wears today's grove unless the spell is on the library's list (looks/on.json), whose pieces tools/looks-blocks.py checks
        var library = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText("looks/on.json")).GetProperty("spells")
            .EnumerateArray().Any(s => s.GetString() == "healing-grove");
        if (light.GetProperty("lifetime").GetDouble() != seconds || light.GetProperty("radius").GetDouble() < radius ||
            (!library && zone.GetProperty("vfx").GetProperty("name").GetString() != "mending-grove"))
            throw new InvalidDataException("Grove light must cover the zone for its whole lifetime.");

        // The three plant layers share a curve. An unequal wind, branch count or
        // opening time would disconnect the leaves and flowers from the stems.
        var layers = new Dictionary<int, double[]>();
        foreach (var p in grove.GetProperty("particles").EnumerateArray())
        {
            var args = Constants(p);
            var mode = (int)args[0];
            if (args[1] != radius || p.GetProperty("lifetime").GetDouble() > seconds ||
                (mode < 4 && p.GetProperty("lifetime").GetDouble() != seconds))
                throw new InvalidDataException("Grove geometry and healing zone disagree.");
            if (mode < 3)
                layers.Add(mode, args[1..]);
        }
        if (layers.Count != 3 || !layers[0].SequenceEqual(layers[1]) || !layers[0].SequenceEqual(layers[2]))
            throw new InvalidDataException("Grove leaves or blossoms are detached from their stems.");

        var sprays = effects.GetProperty("mending-wave").GetProperty("particles").EnumerateArray().Select(Constants).ToArray();
        foreach (var book in new[] { "healing", "abjuration" })
        foreach (var spell in Read(book).GetProperty("spells").EnumerateObject())
        {
            var delivery = spell.Value.GetProperty("delivery");
            if (!delivery.TryGetProperty("vfx", out var vfx) || vfx.ValueKind != JsonValueKind.Object ||
                vfx.GetProperty("name").GetString() != "mending-wave") continue;
            var size = vfx.GetProperty("size").GetDouble();
            if (sprays.Any(a => Math.Abs(a[1] * size - delivery.GetProperty("radius").GetDouble()) > 0.001))
                throw new InvalidDataException($"The healing light falls short or overshoots for {spell.Name}.");
        }
    }

    // Healing Grove's heal: the zone's own number, plus 1 a second for every 5 points of the caster's Intelligence up to 24 more
    // (SupportSpells.GroveBonus, run by the GroveHeal native on each tick). The texts say the base and the most a second.
    public static void IntelligenceHeal()
    {
        var spell = Read("healing").GetProperty("spells").GetProperty("healing-grove");
        var tick = spell.GetProperty("delivery").GetProperty("effects")[0];
        if (tick.GetProperty("run").GetString() != "more-spells.GroveHeal") throw new InvalidDataException("The grove's tick must run GroveHeal.");
        foreach (var (intelligence, bonus) in new[] { (0d, 0), (4.9, 0), (5, 1), (37, 7), (60, 12), (119.9, 23), (120, 24), (400, 24),
                     (-10, 0), (double.NaN, 0) })
            if (MoreSpells.SupportSpells.GroveBonus(intelligence) != bonus)
                throw new InvalidDataException($"Intelligence {intelligence} should add {bonus} a second");
        var most = MoreSpells.SupportSpells.GroveHealBase + MoreSpells.SupportSpells.GroveBonusMost;
        var said = $"recover {MoreSpells.SupportSpells.GroveHealBase} health each second inside it, plus 1 for every " +
            $"{MoreSpells.SupportSpells.GrovePointsPerHealth} points of your Intelligence (at most {most} a second) and a quarter of your staff's damage, raised by your healing bonus.";
        foreach (var text in new[] { spell, spell.GetProperty("eternal") })
            if (!text.GetProperty("description").GetString()!.Contains(said))
                throw new InvalidDataException($"Healing Grove's text must say '{said}'");
    }

    // The caster's healing bonus (the Healer skill, gear). The healing spells' natives make the whole heal, so each must name its own, and a
    // "heal" of the block's beside it would heal twice and show a second number. The texts say the native's number.
    public static void HealingBonus()
    {
        var spells = Read("healing").GetProperty("spells");
        foreach (var (name, run, heal) in new[] { ("healing-word", "WordHeal", MoreSpells.SupportSpells.WordHeal),
                     ("mass-healing-word", "MassWordHeal", MoreSpells.SupportSpells.MassWordHeal),
                     ("mass-cure-wounds", "MassCureHeal", MoreSpells.SupportSpells.MassCureHeal),
                     ("healing-grove", "GroveHeal", MoreSpells.SupportSpells.GroveHealBase) })
        {
            var spell = spells.GetProperty(name);
            var effects = spell.GetProperty("delivery").GetProperty("effects").EnumerateArray().ToArray();
            if (effects[0].GetProperty("run").GetString() != $"more-spells.{run}" || effects.Any(e => e.TryGetProperty("heal", out _)))
                throw new InvalidDataException($"{name} must run more-spells.{run}, which makes the whole heal, and have no heal of its own");
            foreach (var text in new[] { spell, spell.GetProperty("eternal") })
                if (!text.GetProperty("description").GetString()!.Contains($" {heal} health"))
                    throw new InvalidDataException($"{name}'s text must say {heal} health");
        }
        foreach (var (healing, heal, more) in new[] { (1d, 60, 0), (0d, 60, 0), (0.5, 60, 0), (1.15, 60, 9), (1.3, 90, 27), (1.45, 180, 81),
                     (1.15, 16, 2), (1.45, 40, 18), (1.15, 0, 0), (double.NaN, 60, 0), (double.PositiveInfinity, 60, 1_000_000) })
            if (MoreSpells.SupportSpells.HealingBonus(healing, heal) != more)
                throw new InvalidDataException($"A heal of {heal} at {healing} should gain {more}, not {MoreSpells.SupportSpells.HealingBonus(healing, heal)}");
    }

    // What the staff gives a heal (0.3.5): its power once, as in the hit of a damage spell, a quarter of it for each second of the grove; the
    // healing bonus counts on that too. A level 45 staff has 38, a level 1 staff 5. The texts name the staff.
    public static void StaffHeal()
    {
        foreach (var (heal, staff, healing, more) in new[] { (60, 0, 1d, 0), (60, 38, 1d, 38), (60, 5, 1d, 5), (60, 38, 1.15, 53), (90, 38, 1d, 38),
                     (180, 38, 1.45, 136), (60, 0, 1.15, 9), (60, 38, double.NaN, 38) })
            if (MoreSpells.SupportSpells.SpellExtra(heal, staff, healing) != more)
                throw new InvalidDataException($"A heal of {heal} with a staff of {staff} at {healing} should gain {more}, not {MoreSpells.SupportSpells.SpellExtra(heal, staff, healing)}");
        foreach (var (intelligence, staff, healing, more) in new[] { (0d, 0, 1d, 0), (0d, 38, 1d, 9), (120d, 38, 1d, 33), (0d, 3, 1d, 0), (120d, 0, 1.45, 42),
                     (120d, 38, 1.15, 40) })
            if (MoreSpells.SupportSpells.GroveExtra(intelligence, staff, healing) != more)
                throw new InvalidDataException($"The grove at {intelligence} Intelligence with a staff of {staff} at {healing} should gain {more}, not {MoreSpells.SupportSpells.GroveExtra(intelligence, staff, healing)}");
        // the first heals of a session are in the log: what a report is read by
        foreach (var (healing, said) in new (double?, string)[] { (1.45, "healing bonus x1.45)"), (1, "healing bonus x1)"), (null, "healing bonus not readable)") })
        {
            var line = MoreSpells.SupportSpells.HealLine("a healing spell", new Kiln.EntityId(16), new Kiln.EntityId(17), 60, 38, healing, 53);
            if (!line.Contains(" of 60 on ") || !line.Contains(" adds 53 (staff 38, " + said) || !line.EndsWith(", 113 in all"))
                throw new InvalidDataException($"The log line of a heal reads: {line}");
        }
        var spells = Read("healing").GetProperty("spells");
        foreach (var name in new[] { "healing-word", "mass-healing-word", "mass-cure-wounds", "healing-grove" })
            foreach (var text in new[] { spells.GetProperty(name), spells.GetProperty(name).GetProperty("eternal") })
                if (text.GetProperty("description").GetString() is var said && (!said!.Contains("your staff's damage") || !said.Contains("raised by your healing bonus")))
                    throw new InvalidDataException($"{name}'s text must say that the staff and the healing bonus count");
    }

    // The tooltip's line of what a healing spell heals now (0.3.9): the spell's number and what the caster adds, the same sums as the heal.
    public static void HealTooltips()
    {
        var spells = MoreSpells.HealTooltip.Spells;
        if (!spells.Select(s => s.Name).SequenceEqual(new[] { "healing-word", "mass-healing-word", "mass-cure-wounds", "healing-grove" }))
            throw new InvalidDataException("The four healing spells have the line");
        foreach (var (name, staff, healing, intelligence, now, line) in new (string, int, double?, double, int, string)[]
                 {
                     ("healing-word", 38, 1.15, 0, 113, "Heals 113 now: 60 + 38 from your staff, healing bonus x1.15."),
                     ("healing-word", 0, 1, 400, 60, "Heals 60 now: 60 + 0 from your staff, healing bonus x1."),
                     ("mass-cure-wounds", 38, null, 0, 218, "Heals 218 now: 180 + 38 from your staff, healing bonus x1."),
                     ("mass-healing-word", 23, 0.5, 0, 113, "Heals 113 now: 90 + 23 from your staff, healing bonus x1."),     // takes nothing away
                     ("healing-grove", 38, 1.15, 120, 56, "Heals 56 each second now: 16 + 33 from your Intelligence and staff, healing bonus x1.15."),
                 })
        {
            var (spell, caster) = (spells.Single(s => s.Name == name), new MoreSpells.SupportSpells.Caster(staff, healing, intelligence));
            if (MoreSpells.HealTooltip.Heals(spell, caster) != now || MoreSpells.HealTooltip.Line("en", spell, caster) != line)
                throw new InvalidDataException($"{name}'s tooltip reads: {MoreSpells.HealTooltip.Line("en", spell, caster)}");
            var most = spell.Heal + (spell.Grove ? MoreSpells.SupportSpells.GroveExtra(intelligence, staff, healing ?? 1)
                : MoreSpells.SupportSpells.SpellExtra(spell.Heal, staff, healing ?? 1));
            if (most != now) throw new InvalidDataException($"{name} heals {most}, its tooltip says {now}");
        }
        foreach (var (language, said) in new[] { ("fr", "x2,92."), ("de", "x2,92.") })
            if (MoreSpells.HealTooltip.Line(language, spells[0], new MoreSpells.SupportSpells.Caster(23, 2.92, 0)) is var line && (!line.Contains("242") || !line.EndsWith(said)))
                throw new InvalidDataException($"The {language} tooltip reads: {line}");
    }

    private static double[] Constants(JsonElement p)
    {
        var shader = p.GetProperty("shader");
        var args = shader.GetProperty("constants").EnumerateArray().Select(n => n.GetDouble()).ToArray();
        if (shader.GetProperty("file").GetString() != "shaders/build/grove.spv" || args.Length != 8 ||
            p.TryGetProperty("mesh", out var mesh) && mesh.GetString() == "quad-xz")
            throw new InvalidDataException("Restoration needs a volume, with no flat marker.");
        return args;
    }
}
