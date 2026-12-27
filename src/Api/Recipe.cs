namespace WorksheetPack;

public sealed record Recipe(int Grade, int Days, string Difficulty, int Table,
    int Mental, int Arithmetic, int Fractions, int Money, int Time, int Stories,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Version = 0)
{
    public Quote? Review()
    {
        int[] counts = [Mental, Arithmetic, Fractions, Money, Time, Stories];
        if (Version is not (0 or 2) || Grade is < 1 or > 6 || Days is not (1 or 3 or 5 or 7)
            || Difficulty is not ("Easy" or "Medium" or "Hard")
            || Table is < 1 or > 100 || counts.Any(c => c is < 0 or > 20))
            return null;
        var total = counts.Sum();
        if (total is < 1 or > 20 || ((Grade is 1 or 6) && Arithmetic != total))
            return null;

        var free = new int[counts.Length];
        var remaining = Math.Min(total, 10);
        while (remaining > 0)
        {
            for (var i = 0; i < counts.Length && remaining > 0; ++i)
            {
                if (free[i] >= counts[i]) continue;
                free[i]++;
                remaining--;
            }
        }
        return new Quote(total, total * Days, this with
        {
            Days = 1, Mental = free[0], Arithmetic = free[1], Fractions = free[2],
            Money = free[3], Time = free[4], Stories = free[5]
        });
    }
}

public sealed record Quote(int PerDay, int Total, Recipe FreeCopy);
