namespace BLML.Phase1Foundation.Parser
{
    public static class BuiltInFunctionHandler
    {
        private static readonly Dictionary<string, Func<string[], string>> BuiltInFunctions = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Mid", args => args.Length > 2 ? $"{args[0]}.Substring({args[1]} - 1, {args[2]})" : $"{args[0]}.Substring({args[1]} - 1)" },
            { "Left", args => $"{args[0]}.Substring(0, {args[1]})" },
            { "Right", args => $"{args[0]}.Substring({args[0]}.Length - {args[1]})" },
            { "Trim", args => $"{args[0]}.Trim()" },
            { "LTrim", args => $"{args[0]}.TrimStart()" },
            { "RTrim", args => $"{args[0]}.TrimEnd()" },
            { "UCase", args => $"{args[0]}.ToUpper()" },
            { "LCase", args => $"{args[0]}.ToLower()" },
            { "Len", args => $"{args[0]}.Length" },
            { "InStr", args => $"{args[0]}.IndexOf({args[1]}) + 1" },
            { "Replace", args => $"{args[0]}.Replace({args[1]}, {args[2]})" },
            { "Abs", args => $"Math.Abs({args[0]})" },
            { "Sgn", args => $"Math.Sign({args[0]})" },
            { "Int", args => $"Math.Floor({args[0]})" },
            { "Fix", args => $"({args[0]}) >= 0 ? Math.Floor({args[0]}) : Math.Ceiling({args[0]})" },
            { "Round", args => $"Math.Round({args[0]})" },
            { "Sqr", args => $"Math.Sqrt({args[0]})" },
            { "Log", args => $"Math.Log({args[0]})" },
            { "Exp", args => $"Math.Exp({args[0]})" },
            { "Sin", args => $"Math.Sin({args[0]})" },
            { "Cos", args => $"Math.Cos({args[0]})" },
            { "Tan", args => $"Math.Tan({args[0]})" },
            { "Atn", args => $"Math.Atan({args[0]})" },
            { "Rnd", args => "new Random().NextDouble()" },
            { "CStr", args => $"{args[0]}.ToString()" },
            { "CInt", args => $"Convert.ToInt32({args[0]})" },
            { "CDbl", args => $"Convert.ToDouble({args[0]})" },
            { "CSng", args => $"Convert.ToSingle({args[0]})" },
            { "IsNumeric", args => $"double.TryParse({args[0]}, out _)" },
            { "Date", args => $"DateTime.Parse({args[0]})" },
            { "Now", args => "DateTime.Now" },
            { "Year", args => $"({args[0]}).Year" },
            { "Month", args => $"({args[0]}).Month" },
            { "Day", args => $"({args[0]}).Day" },
            { "Hour", args => $"({args[0]}).Hour" },
            { "Minute", args => $"({args[0]}).Minute" },
            { "Second", args => $"({args[0]}).Second" },
            { "DateDiff", args => GenerateDateDiff(args) },
            { "DateAdd", args => GenerateDateAdd(args) },
            { "Weekday", args => $"(int)({args[0]}).DayOfWeek + 1" },
            // Late-bound COM creation - the safe default conversion target for any
            // registered ProgID without first running tlbimp (see
            // Phase6-Advanced/COM/TypeLibConverter.cs for the tlbimp-based early-bound
            // path, used when an interop assembly has already been generated).
            { "CreateObject", args => $"System.Activator.CreateInstance(System.Type.GetTypeFromProgID({args[0]}))" }
        };

        // VB6 DateDiff(interval, date1, date2) counts the interval boundaries crossed
        // between the two dates (e.g. DateDiff("yyyy", #12/31/1999#, #1/1/2000#) = 1,
        // DateDiff("h", #10:59#, #11:00#) = 1), so the generated code compares
        // truncated calendar/clock parts instead of dividing an elapsed TimeSpan.
        // Note that "y" (day of year) behaves like "d", not like "yyyy".
        private static string GenerateDateDiff(string[] args)
        {
            var date1 = $"({args[1]})";
            var date2 = $"({args[2]})";
            return args[0].Trim('"').ToLowerInvariant() switch
            {
                "yyyy" => $"({date2}.Year - {date1}.Year)",
                "q" => $"(({date2}.Year - {date1}.Year) * 4 + ({date2}.Month - 1) / 3 - ({date1}.Month - 1) / 3)",
                "m" => $"(({date2}.Year - {date1}.Year) * 12 + {date2}.Month - {date1}.Month)",
                "y" or "d" => TicksBoundaryDiff(date1, date2, "TimeSpan.TicksPerDay"),
                // "w" counts whole weeks between the dates.
                "w" => $"({TicksBoundaryDiff(date1, date2, "TimeSpan.TicksPerDay")} / 7)",
                // "ww" counts calendar weeks, i.e. Sundays crossed (vbSunday is the default first day of week).
                "ww" => $"(({date2}.Date.AddDays(-(int){date2}.DayOfWeek) - {date1}.Date.AddDays(-(int){date1}.DayOfWeek)).Days / 7)",
                "h" => TicksBoundaryDiff(date1, date2, "TimeSpan.TicksPerHour"),
                "n" => TicksBoundaryDiff(date1, date2, "TimeSpan.TicksPerMinute"),
                "s" => TicksBoundaryDiff(date1, date2, "TimeSpan.TicksPerSecond"),
                _ => $"// TODO: Unsupported DateDiff interval: {args[0]}"
            };
        }

        private static string TicksBoundaryDiff(string date1, string date2, string ticksPerUnit) =>
            $"({date2}.Ticks / {ticksPerUnit} - {date1}.Ticks / {ticksPerUnit})";

        private static string GenerateDateAdd(string[] args)
        {
            var number = args[1];
            var date = $"({args[2]})";
            return args[0].Trim('"').ToLowerInvariant() switch
            {
                "yyyy" => $"{date}.AddYears({number})",
                "q" => $"{date}.AddMonths(3 * ({number}))",
                "m" => $"{date}.AddMonths({number})",
                // "y" (day of year) and "w" (weekday) both add days in VB6.
                "y" or "d" or "w" => $"{date}.AddDays({number})",
                "ww" => $"{date}.AddDays(7 * ({number}))",
                "h" => $"{date}.AddHours({number})",
                "n" => $"{date}.AddMinutes({number})",
                "s" => $"{date}.AddSeconds({number})",
                _ => $"// TODO: Unsupported DateAdd interval: {args[0]}"
            };
        }

        public static bool IsBuiltInFunction(string name)
        {
            return BuiltInFunctions.ContainsKey(name);
        }

        public static string GenerateCShrapCall(string name, string[] args)
        {
            if (BuiltInFunctions.TryGetValue(name, out var generator))
            {
                return generator(args);
            }
            return $"{name}({string.Join(", ", args)})";
        }
    }
}
