using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace EngineCompare
{
    internal static class ComparisonTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Main(string[] arguments)
        {
            CompareEngines();
            Ratings();
            CheckBindings(arguments[0], arguments[1]);
            Console.WriteLine("Passed comparison, engine ratings, and KSP assembly binding checks.");
        }

        private static void CompareEngines()
        {
            var aerobe = new Engine { Key = "AJ10-27", VacuumIsp = 231, SeaIsp = 198, Mass = 98, Throttle = 100 };
            var vanguard = new Engine { Key = "AJ10-37", VacuumIsp = 271, SeaIsp = 122, Mass = 94, Throttle = 30 };
            var noIsp = new Engine { Key = "unknown" };
            var comparisons = new Comparison();
            comparisons.Add(aerobe);
            comparisons.Add(vanguard);
            comparisons.Add(noIsp);
            Check(comparisons.Baseline == aerobe, "First engine is the baseline.");
            Check(Metric.Table[0].Delta(vanguard, comparisons.Baseline, out bool good) == "+40 с" && good, "Vacuum Isp delta.");
            Check(Metric.Table[1].Delta(vanguard, comparisons.Baseline, out good) == "−76 с" && !good, "Sea-level Isp delta.");
            Check(Metric.Table[4].Delta(vanguard, comparisons.Baseline, out good) == "−4 кг" && good, "Lower dry mass is favorable.");
            Check(Metric.Table[6].Delta(vanguard, comparisons.Baseline, out good) == "−70 п. п." && good, "Throttle delta in percentage points.");
            Check(Metric.Table[0].Value(noIsp) == "—" && Metric.Table[0].Delta(noIsp, comparisons.Baseline, out good) == "",
                "An absent value has no delta.");
            Check(Metric.Table[0].Delta(aerobe, comparisons.Baseline, out good) == "", "No delta for the baseline.");
            comparisons.SetBaseline(vanguard);
            Check(Metric.Table[0].Delta(aerobe, comparisons.Baseline, out good) == "−40 с" && !good, "Changing the baseline updates the delta.");
            var updated = comparisons.Add(new Engine { Key = vanguard.Key, VacuumIsp = 272 });
            Check(comparisons.Engines.Count == 3 && comparisons.Baseline == updated && comparisons.Contains(vanguard.Key),
                "Re-adding a placed engine updates its column and retains its baseline.");
            comparisons.Remove(updated);
            Check(comparisons.Baseline == aerobe, "Deleting the baseline selects the first remaining engine.");
            comparisons.Remove(aerobe);
            comparisons.Remove(noIsp);
            Check(comparisons.Baseline == null && comparisons.Engines.Count == 0, "Empty comparison can be reused.");
        }

        private static void Ratings()
        {
            Check(Math.Abs(Engine.AtPressure(33.8, 271, 122).Value - 15.21623616) < 0.001, "Sea-level thrust at constant mass flow.");
            Check(Engine.AtPressure(33.8, 0, 122) == null && Engine.AtPressure(33.8, 271, null) == null,
                "An unavailable or zero vacuum Isp is not a valid divisor.");
            Check(Engine.MinimumThrottle(25, 100) == 25 && Engine.MinimumThrottle(0, 100) == 0
                && Engine.MinimumThrottle(101, 100) == null, "Minimum throttle and invalid range.");
            Check(Engine.ResolveConfigIgnitions(0, -1, false) == -1, "RealFuels zero is unlimited by default.");
            Check(Engine.ResolveConfigIgnitions(0, -1, true) == 0, "Literal zero requires ground clamps.");
            Check(Engine.ResolveConfigIgnitions(-2, 5, false) == 3 && Engine.ResolveConfigIgnitions(-2, -1, false) == 1,
                "Tech level ignition count is clamped to one.");
            Check(Engine.Finite(double.NaN) == null && Engine.Finite(double.PositiveInfinity) == null, "Invalid readings remain unknown.");
        }

        private static void CheckBindings(string plugin, string realFuelsPath)
        {
            var assembly = Assembly.LoadFrom(plugin);
            var window = assembly.GetType("EngineCompare.EditorWindow", throwOnError: true);
            var module = assembly.GetType("EngineCompare.EngineComparePart", throwOnError: true);
            var startup = window.GetCustomAttributesData().Single(attribute => attribute.AttributeType.Name == "KSPAddon");
            var scene = startup.ConstructorArguments[0];
            Check(Enum.ToObject(scene.ArgumentType, scene.Value).Equals(Enum.Parse(scene.ArgumentType, "EditorAny")),
                "The addon starts in the editor.");
            Check(module.BaseType.Name == "PartModule", "ModuleManager can attach the comparison action to a part.");
            var action = module.GetMethod("CompareEngine").GetCustomAttributesData()
                .Single(attribute => attribute.AttributeType.Name == "KSPEvent");
            Check(action.NamedArguments.Any(argument => argument.MemberName == "guiActiveEditor" && (bool)argument.TypedValue.Value),
                "The comparison action is available in the VAB part menu.");
            Check(!assembly.GetReferencedAssemblies().Any(reference => reference.Name == "RealFuels" || reference.Name == "HUDReplacer"),
                "Stock installations can load the DLL without the optional mods.");

            if (!File.Exists(realFuelsPath)) return;
            var realFuels = Assembly.LoadFrom(realFuelsPath);
            var configs = realFuels.GetType("RealFuels.ModuleEngineConfigsBase", throwOnError: true);
            var ratings = realFuels.GetType("RealFuels.ModuleEnginesRF", throwOnError: true);
            var levels = realFuels.GetType("RealFuels.EngineConfigTechLevels", throwOnError: true);
            Check(configs.GetField("configs") != null && configs.GetField("pModule") != null
                && configs.GetMethod("BuildConfigRows") != null && levels.GetMethod("UnlockedConfig") != null,
                "The installed RealFuels exposes config rows and unlock data.");
            Check(ratings.GetField("ignitions") != null && ratings.GetField("ratedBurnTime") != null
                && ratings.GetField("pressureFed") != null, "The installed RealFuels exposes the displayed ratings.");
        }
    }
}
