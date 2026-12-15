using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core.Combat;

namespace Game.Net
{
    public sealed class NetworkExperimentSettings
    {
        private NetworkExperimentSettings(
            bool prediction,
            int inputRate,
            int snapshotRate,
            int rtt,
            int loss,
            bool route,
            HarpoonMode weapon)
        {
            Prediction = prediction;
            InputRate = inputRate;
            SnapshotRate = snapshotRate;
            RttMs = rtt;
            LossPercent = loss;
            Route = route;
            Weapon = weapon;
        }

        public bool Prediction { get; }
        public int InputRate { get; }
        public int SnapshotRate { get; }
        public int RttMs { get; }
        public int LossPercent { get; }
        public bool Route { get; }
        public HarpoonMode Weapon { get; }
        public string Scenario => $"lab03-pred-{Prediction}-input-{InputRate}-snap-{SnapshotRate}-rtt-{RttMs}-loss-{LossPercent}-route-{Route}-weapon-{Weapon}";

        public static NetworkExperimentSettings Parse(string[] arguments)
        {
            if (Array.IndexOf(arguments, "--lab") < 0)
            {
                return null;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < arguments.Length; i++)
            {
                string key = arguments[i];
                if (!key.StartsWith("--lab-", StringComparison.Ordinal))
                {
                    continue;
                }

                if (key != "--lab-prediction" && key != "--lab-input-hz" && key != "--lab-snapshot-hz"
                    && key != "--lab-rtt-ms" && key != "--lab-loss-percent" && key != "--lab-route" && key != "--lab-weapon")
                {
                    throw new ArgumentException("Unknown experiment option: " + key);
                }

                if (++i >= arguments.Length || !values.TryAdd(key, arguments[i]))
                {
                    throw new ArgumentException("Missing value or duplicate experiment option: " + key);
                }
            }

            return new NetworkExperimentSettings(
                ReadSwitch(values, "--lab-prediction", true),
                ReadChoice(values, "--lab-input-hz", 30, 10, 20, 30),
                ReadChoice(values, "--lab-snapshot-hz", 30, 10, 20, 30),
                ReadChoice(values, "--lab-rtt-ms", 0, 0, 100, 200, 300),
                ReadChoice(values, "--lab-loss-percent", 0, 0, 5),
                ReadSwitch(values, "--lab-route", false),
                ReadWeapon(values));
        }

        private static HarpoonMode ReadWeapon(Dictionary<string, string> values)
        {
            if (!values.TryGetValue("--lab-weapon", out string value) || value == "projectile")
            {
                return HarpoonMode.Projectile;
            }

            return value switch
            {
                "instant" => HarpoonMode.Instant,
                "rewind" => HarpoonMode.Rewind,
                _ => throw new ArgumentException("Unknown laboratory weapon.")
            };
        }

        private static bool ReadSwitch(Dictionary<string, string> values, string key, bool fallback)
        {
            if (!values.TryGetValue(key, out string value))
            {
                return fallback;
            }

            if (value != "on" && value != "off")
            {
                throw new ArgumentException(key + " expects on or off.");
            }

            return value == "on";
        }

        private static int ReadChoice(Dictionary<string, string> values, string key, int fallback, params int[] choices)
        {
            if (!values.TryGetValue(key, out string value))
            {
                return fallback;
            }

            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                || Array.IndexOf(choices, number) < 0)
            {
                throw new ArgumentException("Unsupported experiment value for " + key);
            }

            return number;
        }
    }
}
