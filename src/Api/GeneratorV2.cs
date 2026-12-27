namespace WorksheetPack;

// Keep the six streams and draw order aligned with practice.ts.
// Reducing a copy does not change the first questions within each skill.
internal static class GeneratorV2
{
    public static Question[][] Generate(Recipe r, uint seed)
    {
        int[] counts = [r.Arithmetic, r.Fractions, r.Stories, r.Mental, r.Money, r.Time];
        var days = Enumerable.Range(0, r.Days).Select(_ => new List<Question>()).ToArray();
        for (int skill = 0; skill < counts.Length; skill++)
        {
            var count = counts[skill];
            if (count == 0) continue;
            var stream = new Stream(r, seed, skill);
            var seen = new HashSet<string>();
            for (int i = 0; i < count * r.Days; i++)
            {
                var q = stream.Build(skill,i);
                if (skill != 0)
                {
                    for (int attempt = 0; seen.Contains(q.Prompt) && attempt < 1024; attempt++)
                        q = stream.Build(skill,i);
                    seen.Add(q.Prompt);
                }
                days[i / count].Add(q);
            }
        }
        return days.Select(d => d.ToArray()).ToArray();
    }

    private sealed class Stream
    {
        private uint state;
        private readonly int table, level, max;
        private readonly int[] facts;
        private readonly List<Question> fractions = [];
        private static readonly int[] Steps = [2,3,5,10,4,6,7,9,12];

        public Stream(Recipe r, uint seed, int skill)
        {
            state = unchecked(seed + (uint)((skill + 1) * 785413));
            var difficulty = r.Difficulty switch { "Easy" => 0, "Medium" => 1, _ => 2 };
            level = Math.Clamp((r.Grade-2)*2+difficulty,0,8);
            max = new[]{12,20,30,50,80,100,150,200,300}[level];
            table = r.Table;
            if (skill == 1)
                for (int d=2; d<=Math.Min(12,5+level); d++)
                    for (int n=1; n<d; n++)
                        for (int k=1; k<=14+level; k++)
                            fractions.Add(new($"{n}/{d} of {k*d}",n*k));
            facts = Enumerable.Range(1,new[]{12,20,30}[difficulty]).ToArray();
        }

        private int Pick(int size)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (int)((long)state * size >> 32);
        }

        public Question Build(int skill, int i)
        {
            switch (skill)
            {
                case 0:
                    var pos = i % facts.Length;
                    if (pos == 0)
                    {
                        var last = facts[^1];
                        for (int j = facts.Length - 1; j > 0; j--)
                        {
                            var p = Pick(j+1);
                            (facts[j],facts[p]) = (facts[p],facts[j]);
                        }
                        if (facts[0] == last) (facts[0],facts[1]) = (facts[1],facts[0]);
                    }
                    var factor = facts[pos];
                    var product = table*factor;
                    return (i / facts.Length) switch
                    {
                        0 => new($"{table} × {factor}", product),
                        1 => new($"{table} × ? = {product}",factor),
                        2 => new($"{product} ÷ {table}",factor),
                        3 => new($"? × {table} = {product}",factor),
                        4 => new($"{product} ÷ ? = {factor}",table),
                        5 => new($"? ÷ {table} = {factor}",product),
                        6 => new($"{product}, {product+table}, ?",product+2*table),
                        7 => new($"{product}, ?, {product+2*table}",product+table),
                        8 => new($"?, {product+table}, {product+2*table}",product),
                        9 => new($"{product+2*table}, {product+table}, ?",product),
                        10 => new($"{product+2*table}, ?, {product}",product+table),
                        _ => new($"?, {product+table}, {product}",product+2*table)
                    };
                case 1:
                    var index = Pick(fractions.Count);
                    var fraction = fractions[index];
                    fractions[index] = fractions[^1];
                    fractions.RemoveAt(fractions.Count-1);
                    return fraction;
                case 2:
                    var pages = 2+Pick(max-1);
                    var part = 1+Pick(pages-1);
                    var x = 2+Pick(6+level);
                    var y = 2+Pick(6+level);
                    return (i%4) switch
                    {
                        0 => new($"{x} trays hold {y} apples each. How many apples in all?",x*y),
                        1 => new($"Mira reads {pages} pages on Monday and {part} on Tuesday. How many pages in all?",pages+part),
                        2 => new($"A bus has {pages} riders. {part} get off. How many remain?",pages-part),
                        _ => new($"Share {x*y} pencils equally among {x} children. How many does each get?",y)
                    };
                case 3:
                    var a = 2+Pick(max-1);
                    var b = 1+Pick(a-1);
                    if (i%4 == 0) return new($"{a} + {b}",a+b);
                    if (i%4 == 1) return new($"{a} − {b}",a-b);
                    if (i%4 == 2) return new($"{b} + ? = {a}",a-b);
                    var step = Steps[Pick(Math.Min(9,3+level))];
                    var start = Pick(max+1);
                    return new($"{start}, {start+step}, {start+2*step}, ?",start+3*step);
                case 4:
                    var cost = 1+Pick(max);
                    var extra = 1+Pick(max);
                    return i%2 == 0 ? new($"Spend ₹{cost} from ₹{cost+extra}. Change in rupees?",extra)
                        : new($"A pen costs ₹{cost} and a book costs ₹{extra}. Total in rupees?",cost+extra);
                default:
                    var h = 1+Pick(3+level);
                    var m = Pick(60);
                    if (i%2 == 0) return new($"How many minutes in {h} h {m} min?",h*60+m);
                    var from = Pick(30);
                    var to = from+1+Pick(59-from);
                    return new($"Minutes from {h}:{from:D2} to {h}:{to:D2}?",to-from);
            }
        }
    }
}
