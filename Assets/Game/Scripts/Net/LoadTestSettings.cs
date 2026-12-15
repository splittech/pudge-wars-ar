using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core.Geometry;

namespace Game.Net
{
    public sealed class LoadTestSettings
    {
        public string Role { get; private set; } = "host";
        public string Address { get; private set; } = "127.0.0.1";
        public int Count { get; private set; } = 100;
        public int Seed { get; private set; } = 12345;
        public ArenaInterestMode Mode { get; private set; } = ArenaInterestMode.Grid;
        public float Radius { get; private set; } = 30;
        public double RebuildInterval { get; private set; } = 0.25;
        public double Duration { get; private set; } = 240;
        public bool Route { get; private set; } = true;
        public int SendRate { get; private set; } = 30;
        public bool HalfPacking { get; private set; }

        public static LoadTestSettings Parse(string[] arguments)
        {
            var result = new LoadTestSettings();
            var seen = new HashSet<string>();
            for (int i = 0; i < arguments.Length; i++)
            {
                string key = arguments[i];
                if (!key.StartsWith("--loadlab-", StringComparison.Ordinal))
                {
                    continue;
                }

                if (++i >= arguments.Length || !seen.Add(key))
                {
                    throw new ArgumentException("Missing or duplicate load experiment option: " + key);
                }

                string value = arguments[i];
                switch (key)
                {
                    case "--loadlab-hz":
                        result.SendRate = int.Parse(value, CultureInfo.InvariantCulture);
                        if (result.SendRate != 10 && result.SendRate != 20 && result.SendRate != 30 && result.SendRate != 60)
                        {
                            throw new ArgumentException("Load send rate must be 10,20,30 or 60.");
                        }

                        break;
                    case "--loadlab-packing":
                        if (value != "float" && value != "half")
                        {
                            throw new ArgumentException("Load packing must be float or half.");
                        }

                        result.HalfPacking = value == "half";
                        break;
                    case "--loadlab-role":
                        if (value != "host" && value != "server" && value != "client")
                        {
                            throw new ArgumentException("Unsupported load experiment role.");
                        }

                        result.Role = value;
                        break;
                    case "--loadlab-address":
                        result.Address = value;
                        break;
                    case "--loadlab-count":
                        result.Count = int.Parse(value, CultureInfo.InvariantCulture);
                        if (result.Count != 10 && result.Count != 25 && result.Count != 50 && result.Count != 100)
                        {
                            throw new ArgumentException("Load target count must be 10, 25, 50 or 100.");
                        }

                        break;
                    case "--loadlab-seed":
                        result.Seed = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--loadlab-aoi":
                        result.Mode = value switch
                        {
                            "all" => ArenaInterestMode.All,
                            "distance" => ArenaInterestMode.Distance,
                            "grid" => ArenaInterestMode.Grid,
                            _ => throw new ArgumentException("Unsupported AOI mode.")
                        };
                        break;
                    case "--loadlab-radius":
                        result.Radius = (float)Positive(value, 200);
                        break;
                    case "--loadlab-interval":
                        result.RebuildInterval = Positive(value, 5);
                        break;
                    case "--loadlab-duration":
                        result.Duration = Positive(value, 3600);
                        break;
                    case "--loadlab-route":
                        if (value != "on" && value != "off")
                        {
                            throw new ArgumentException("Route expects on or off.");
                        }

                        result.Route = value == "on";
                        break;
                    default:
                        throw new ArgumentException("Unknown load experiment option: " + key);
                }
            }

            return result;
        }

        private static double Positive(string value, double maximum)
        {
            double number = double.Parse(value, CultureInfo.InvariantCulture);
            if (!double.IsFinite(number) || number <= 0 || number > maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            return number;
        }
    }
}
