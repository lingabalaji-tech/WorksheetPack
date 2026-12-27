using WorksheetPack;
var week = new Recipe(4, 7, "Medium", 7, 0, 4, 2, 0, 0, 2);
Check(week.Review() is { PerDay: 8, Total: 56, FreeCopy.Days: 1 });
var full = week with { Arithmetic = 16 };
Check(full.Review()?.FreeCopy == (week with { Days = 1, Arithmetic = 6 }));
Check(full.Arithmetic == 16 && full.Days == 7);
foreach (var invalid in new[] { week with { Grade = 6 }, week with { Days = 4 },
    week with { Mental = -1 }, week with { Mental = int.MaxValue }, full with { Mental = 1 },
    week with { Arithmetic = 0, Fractions = 0, Stories = 0 } })
    Check(invalid.Review() is null);
Console.WriteLine("Recipe checks passed");
static void Check(bool ok)
{
    if (!ok) throw new InvalidOperationException("Recipe contract failed");
}
