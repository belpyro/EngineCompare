using System;
using System.Collections.Generic;
using System.Globalization;

namespace EngineCompare
{
    internal sealed class Engine
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
        public string Fuel { get; set; }
        public string IgnitionNote { get; set; }
        public string Feed { get; set; }
        public double? VacuumIsp { get; set; }
        public double? SeaIsp { get; set; }
        public double? VacuumThrust { get; set; }
        public double? SeaThrust { get; set; }
        public double? Mass { get; set; }
        public double? Cost { get; set; }
        public double? Throttle { get; set; }
        public double? Ignitions { get; set; }
        public double? Burn { get; set; }
        public double? ContinuousBurn { get; set; }

        public static double? AtPressure(double? vacuumThrust, double? vacuumIsp, double? pressureIsp)
        {
            if (!(vacuumIsp > 0) || !(pressureIsp >= 0)) return null;
            return vacuumThrust * pressureIsp / vacuumIsp;
        }

        public static double? MinimumThrottle(double? minimum, double? maximum)
        {
            return minimum >= 0 && maximum > 0 && minimum <= maximum ? minimum / maximum * 100 : null;
        }

        public static double? Finite(double number)
        {
            return double.IsNaN(number) || double.IsInfinity(number) ? (double?)null : number;
        }

        public static int ResolveConfigIgnitions(int value, int techLevel, bool literalZero)
        {
            if (value < 0) return Math.Max(1, techLevel + value);
            return value == 0 && !literalZero ? -1 : value;
        }
    }

    internal sealed class Comparison
    {
        private readonly List<Engine> engines = new List<Engine>();
        public IReadOnlyList<Engine> Engines => engines;
        public Engine Baseline { get; private set; }

        public bool Contains(string key) => engines.Exists(engine => engine.Key == key);

        public Engine Add(Engine engine)
        {
            var existing = engines.FindIndex(item => item.Key == engine.Key);
            if (existing >= 0)
            {
                if (engines[existing] == Baseline) Baseline = engine;
                engines[existing] = engine;
            }
            else
            {
                engines.Add(engine);
                if (Baseline == null) Baseline = engine;
            }
            return engine;
        }

        public void SetBaseline(Engine engine)
        {
            if (engines.Contains(engine)) Baseline = engine;
        }

        public void Remove(Engine engine)
        {
            if (!engines.Remove(engine) || Baseline != engine) return;
            Baseline = engines.Count == 0 ? null : engines[0];
        }
    }

    internal sealed class Metric
    {
        private static readonly CultureInfo DisplayCulture = CultureInfo.GetCultureInfo("ru-RU");
        public readonly string Label;
        public readonly Func<Engine, double?> Number;
        public readonly Func<Engine, string> Text;
        private readonly string unit, deltaUnit;
        private readonly int decimals;
        private readonly bool preferLower;

        public Metric(string label, Func<Engine, double?> number, string unit, int decimals = 2,
            bool preferLower = false, string deltaUnit = null, Func<Engine, string> text = null)
        {
            Label = label;
            Number = number;
            Text = text;
            this.unit = unit;
            this.deltaUnit = deltaUnit ?? unit;
            this.decimals = decimals;
            this.preferLower = preferLower;
        }

        public Metric(string label, Func<Engine, string> text) : this(label, null, "", text: text) { }

        public string Value(Engine engine)
        {
            var number = Number?.Invoke(engine);
            if (number.HasValue) return Format(number.Value, unit);
            var text = Text?.Invoke(engine);
            return string.IsNullOrWhiteSpace(text) ? "—" : text;
        }

        public string Delta(Engine engine, Engine baseline, out bool positive)
        {
            positive = false;
            if (engine == baseline || baseline == null || Number == null) return "";
            var diff = Number(engine) - Number(baseline);
            if (!diff.HasValue) return "";
            var rounded = Math.Round(diff.Value, decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0) return "";
            positive = preferLower ? rounded < 0 : rounded > 0;
            return (rounded > 0 ? "+" : "−") + Format(Math.Abs(rounded), deltaUnit);
        }

        private string Format(double value, string suffix)
        {
            var pattern = decimals == 0 ? "0" : "0." + new string('#', decimals);
            return value.ToString(pattern, DisplayCulture) + (suffix.Length == 0 ? "" : " " + suffix);
        }

        public static readonly Metric[] Table =
        {
            new Metric("Isp · вакуум", e => e.VacuumIsp, "с"),
            new Metric("Isp · 1 атм", e => e.SeaIsp, "с"),
            new Metric("Тяга · вакуум", e => e.VacuumThrust, "кН"),
            new Metric("Тяга · 1 атм", e => e.SeaThrust, "кН"),
            new Metric("Сухая масса", e => e.Mass, "кг", preferLower: true),
            new Metric("Сухая стоимость", e => e.Cost, "√", preferLower: true),
            new Metric("Мин. дроссель", e => e.Throttle, "%", preferLower: true, deltaUnit: "п. п."),
            new Metric("Запуски", e => e.Ignitions, "", decimals: 0, text: e => e.IgnitionNote),
            new Metric("Номинальный ресурс", e => e.Burn, "с"),
            new Metric("Непрерывная работа", e => e.ContinuousBurn, "с"),
            new Metric("Баки высокого давления", e => e.Feed),
            new Metric("Топливо", e => e.Fuel)
        };
    }
}
