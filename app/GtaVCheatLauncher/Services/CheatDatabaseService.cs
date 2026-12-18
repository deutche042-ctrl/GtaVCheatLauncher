using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using GtaVCheatLauncher.Models;

namespace GtaVCheatLauncher.Services
{
    public sealed class CheatDatabaseService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public string CheatsFilePath { get; }

        public CheatDatabaseService()
        {
            CheatsFilePath = Path.Combine(AppContext.BaseDirectory, "cheats.json");
        }

        public List<CheatItem> LoadOrCreateCheats()
        {
            if (!File.Exists(CheatsFilePath))
            {
                List<CheatItem> defaults = GetDefaultCheats();
                SaveCheats(defaults);
                return defaults;
            }

            try
            {
                string json = File.ReadAllText(CheatsFilePath);
                List<CheatItem>? parsed = JsonSerializer.Deserialize<List<CheatItem>>(json, JsonOptions);
                if (parsed != null && parsed.Count > 0)
                {
                    return parsed;
                }
            }
            catch
            {
                // If user-edited JSON is invalid, fall back safely without overwriting their file
            }

            return GetDefaultCheats();
        }

        private void SaveCheats(List<CheatItem> cheats)
        {
            try
            {
                string json = JsonSerializer.Serialize(cheats, JsonOptions);
                File.WriteAllText(CheatsFilePath, json);
            }
            catch
            {
                // Ignore transient I/O errors
            }
        }

        /// <summary>
        /// Display order of the "All" list: the cheats people actually reach for come first,
        /// everything else keeps its database order.
        /// </summary>
        public static readonly string[] PriorityOrder =
        {
            "PAINKILLER",   // 5 min invincibility
            "TURTLE",       // max health + armour + repair
            "TOOLUP",       // full weapons and ammo
            "POWERUP",      // special ability refill
            "HIGHEX",       // explosive ammo
            "INCENDIARY",   // flaming bullets
            "HOTHANDS",     // explosive melee
            "CATCHME",      // fast run
            "GOTGILLS",     // fast swim
            "HOPTOIT",      // super jump
            "SKYDIVE",      // parachute
            "SKYFALL",      // skyfall
            "LAWYERUP",     // lower wanted level
            "FUGITIVE",     // raise wanted level
            "DEADEYE",      // slow motion aim
            "SLOWMO",       // slow motion gameplay
            "FLOATER",      // moon gravity
            "SNOWDAY",      // slippery cars
            "MAKEITRAIN",   // weather
            "LIQUOR",       // drunk mode
            "JRTALENT",     // director mode
        };

        public static List<CheatItem> OrderForAll(List<CheatItem> items)
        {
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < PriorityOrder.Length; i++)
            {
                rank[PriorityOrder[i]] = i;
            }

            return items
                .Select((item, index) => (item, index))
                .OrderBy(pair => rank.TryGetValue((pair.item.Code ?? string.Empty).Trim(), out int position)
                    ? position
                    : int.MaxValue)
                .ThenBy(pair => pair.index)
                .Select(pair => pair.item)
                .ToList();
        }

        public static List<CheatItem> GetDefaultCheats() => new()
        {
            // Player
            new CheatItem { Name = "Invincibility (5 Min)", Code = "PAINKILLER", Category = "Player", Description = "Grants 5 minutes of invincibility", DurationSeconds = 300 },
            new CheatItem { Name = "Max Health & Armor", Code = "TURTLE", Category = "Player", Description = "Refills health, armor, and repairs current vehicle" },
            new CheatItem { Name = "Fast Run", Code = "CATCHME", Category = "Player", Description = "Increases sprinting speed" },
            new CheatItem { Name = "Fast Swim", Code = "GOTGILLS", Category = "Player", Description = "Increases swimming speed" },
            new CheatItem { Name = "Super Jump", Code = "HOPTOIT", Category = "Player", Description = "Jump significantly higher" },
            new CheatItem { Name = "Give Parachute", Code = "SKYDIVE", Category = "Player", Description = "Equips a parachute" },
            new CheatItem { Name = "Skyfall", Code = "SKYFALL", Category = "Player", Description = "Spawns player high in the sky for freefall" },
            new CheatItem { Name = "Recharge Special Ability", Code = "POWERUP", Category = "Player", Description = "Refills character special ability meter" },
            new CheatItem { Name = "Drunk Mode", Code = "LIQUOR", Category = "Player", Description = "Enables intoxicated camera and movement" },
            new CheatItem { Name = "Slow Motion Aim", Code = "DEADEYE", Category = "Player", Description = "Slows time while aiming (stackable up to 3x)" },

            // Wanted
            new CheatItem { Name = "Lower Wanted Level", Code = "LAWYERUP", Category = "Wanted", Description = "Reduces wanted level by 1 star" },
            new CheatItem { Name = "Raise Wanted Level", Code = "FUGITIVE", Category = "Wanted", Description = "Increases wanted level by 1 star" },

            // Weapons
            new CheatItem { Name = "Give Weapons & Ammo", Code = "TOOLUP", Category = "Weapons", Description = "Unlocks weapons with extra ammunition" },
            new CheatItem { Name = "Explosive Ammo", Code = "HIGHEX", Category = "Weapons", Description = "Bullets detonate on impact" },
            new CheatItem { Name = "Flaming Bullets", Code = "INCENDIARY", Category = "Weapons", Description = "Bullets ignite targets on impact" },
            new CheatItem { Name = "Explosive Melee", Code = "HOTHANDS", Category = "Weapons", Description = "Melee punches trigger explosions" },

            // Vehicles
            new CheatItem { Name = "Spawn Buzzard Chopper", Code = "BUZZOFF", Category = "Vehicles", Description = "Spawns Buzzard Attack Helicopter" },
            new CheatItem { Name = "Spawn Comet", Code = "COMET", Category = "Vehicles", Description = "Spawns Pfister Comet sports car" },
            new CheatItem { Name = "Spawn Rapid GT", Code = "RAPIDGT", Category = "Vehicles", Description = "Spawns Dewbauchee Rapid GT sports car" },
            new CheatItem { Name = "Spawn Stretch Limo", Code = "VINEWOOD", Category = "Vehicles", Description = "Spawns Dundreary Stretch limousine" },
            new CheatItem { Name = "Spawn Trashmaster", Code = "TRASHED", Category = "Vehicles", Description = "Spawns Trashmaster garbage truck" },
            new CheatItem { Name = "Spawn Caddy (Golf Cart)", Code = "HOLEIN1", Category = "Vehicles", Description = "Spawns golf cart" },
            new CheatItem { Name = "Spawn PCJ-600 Motorcycle", Code = "ROCKET", Category = "Vehicles", Description = "Spawns Shitzu PCJ-600 sport bike" },
            new CheatItem { Name = "Spawn Sanchez Dirt Bike", Code = "OFFROAD", Category = "Vehicles", Description = "Spawns Maibatsu Sanchez dirt bike" },
            new CheatItem { Name = "Spawn BMX", Code = "BANDIT", Category = "Vehicles", Description = "Spawns BMX bicycle" },
            new CheatItem { Name = "Spawn Stunt Plane", Code = "BARNSTORM", Category = "Vehicles", Description = "Spawns Mallard Stunt Plane" },
            new CheatItem { Name = "Spawn Duster Plane", Code = "FLYSPRAY", Category = "Vehicles", Description = "Spawns Duster crop-duster plane" },
            new CheatItem { Name = "Slippery Cars (Drift)", Code = "SNOWDAY", Category = "Vehicles", Description = "Reduces vehicle traction for drifting" },

            // World
            new CheatItem { Name = "Change Weather", Code = "MAKEITRAIN", Category = "World", Description = "Cycles through weather presets" },
            new CheatItem { Name = "Moon Gravity", Code = "FLOATER", Category = "World", Description = "Reduces gravity for vehicles and jumps" },
            new CheatItem { Name = "Slow Motion Gameplay", Code = "SLOWMO", Category = "World", Description = "Slows game speed (stackable up to 3x)" },
            new CheatItem { Name = "Director Mode", Code = "JRTALENT", Category = "World", Description = "Opens Director Mode" }
        };
    }
}
