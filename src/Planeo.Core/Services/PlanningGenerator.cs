using Microsoft.EntityFrameworkCore;
using Planeo.Core.Data;
using Planeo.Core.Models;

namespace Planeo.Core.Services;

public sealed record PlanTradeResult(int TradeId, string TradeName, int Technicians, int Occurrences, int MpIgnored);

/// <summary>Génération du planning de charge : pour chaque MP qui a des mois de réalisation, un technicien du corps de métier par
/// mois (ou plusieurs si « techniciens requis » &gt; 1), réparti équitablement en nombre et en heures, chaque mois et sur l'année, et
/// équitablement entre techniciens au sein d'une famille.
///
/// Stabilité : régénérer la même année garde les affectations (un technicien parti voit les siennes reprises, un technicien
/// ajouté se met au niveau des autres en reprenant le moins possible ; les mois déjà commencés ou passés ne bougent pas).
/// Rotation : une nouvelle année part de l'année précédente décalée d'un technicien, donc personne n'a la même MP le même mois.</summary>
public static class PlanningGenerator
{
    /// <summary>Un passage d'une MP à planification manuelle (hors planification automatique) : son technicien est saisi à la main
    /// à la génération. <see cref="TechnicianId"/> reprend l'affectation existante de l'année.</summary>
    public sealed class ManualSlot
    {
        public int TaskId { get; init; }
        public string Corps { get; init; } = "";
        public int? Numero { get; init; }
        public string Titre { get; init; } = "";
        public int Month { get; init; }
        public int Slot { get; init; }
        public int Slots { get; init; }
        public List<(int Id, string Name)> Team { get; init; } = new();
        public int? TechnicianId { get; set; }
    }

    /// <summary>Les passages à saisir à la main : chaque mois de chaque MP à planification manuelle (un par technicien requis), pour
    /// les corps de métier qui ont une équipe.</summary>
    public static List<ManualSlot> ManualSlots(PlaneoDbContext db, int year)
    {
        var result = new List<ManualSlot>();
        foreach (var trade in db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
        {
            var tasks = db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == trade.Id && t.PlanificationManuelle).OrderBy(t => t.NumeroMp).ThenBy(t => t.Id).ToList();
            if (tasks.Count == 0) continue;
            var linked = db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == trade.Id).Select(l => l.TechnicianId).ToList();
            var team = db.Technicians.AsNoTracking().Where(t => !t.Inactif && linked.Contains(t.Id)).OrderBy(t => t.Ordre).ThenBy(t => t.Nom).ThenBy(t => t.Id)
                .Select(t => new { t.Id, t.Nom }).ToList().Select(t => (t.Id, t.Nom)).ToList();
            if (team.Count == 0) continue;
            var ids = tasks.Select(t => t.Id).ToList();
            var current = db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year && ids.Contains(a.TaskId)).ToList()
                .GroupBy(a => (a.TaskId, a.Month, a.Slot)).ToDictionary(g => g.Key, g => g.First().TechnicianId);
            foreach (var t in tasks)
            {
                var slots = Math.Min(Math.Max(1, t.TechniciensRequis), team.Count);
                foreach (var m in MpMonths.Parse(t.Mois))
                    for (var s = 0; s < slots; s++)
                        result.Add(new ManualSlot
                        {
                            TaskId = t.Id, Corps = trade.Nom, Numero = t.NumeroMp, Titre = t.Titre, Month = m, Slot = s, Slots = slots, Team = team,
                            TechnicianId = current.TryGetValue((t.Id, m, s), out var tech) && team.Any(x => x.Id == tech) ? tech : null
                        });
            }
        }
        return result;
    }

    /// <param name="manual">Technicien de chaque passage des MP à planification manuelle (clé : MP, mois, rang), saisi par l'utilisateur ;
    /// sinon l'affectation existante de l'année. Ces passages sont figés : l'équilibrage ne les déplace pas mais en tient compte.</param>
    public static List<PlanTradeResult> Generate(PlaneoDbContext db, int year, DateTime today, Dictionary<(int Task, int Month, int Slot), int>? manual = null)
    {
        var results = new List<PlanTradeResult>();
        var allTaskIds = db.MaintenanceTasks.AsNoTracking().Select(t => t.Id).ToHashSet();
        db.PlanningAssignments.RemoveRange(db.PlanningAssignments.Where(a => !allTaskIds.Contains(a.TaskId)).ToList()); // MP supprimées
        db.SaveChanges();

        // Durée de chaque MP (manquante : moyenne de son corps de métier), pour la charge que les autres corps de métier font peser
        // sur un technicien rattaché à plusieurs.
        var hoursOf = new Dictionary<int, double>();
        foreach (var g in db.MaintenanceTasks.AsNoTracking().ToList().GroupBy(t => t.TradeId))
        {
            var known = g.Where(t => t.HeuresTheoriques is > 0 && MpMonths.Parse(t.Mois).Count > 0).Select(t => t.HeuresTheoriques!.Value).ToList();
            var average = known.Count > 0 ? known.Average() : 1.0;
            foreach (var t in g) hoursOf[t.Id] = t.HeuresTheoriques is > 0 ? t.HeuresTheoriques!.Value : average;
        }

        // Technicien dans plusieurs corps de métier : deux passes, pour que chaque corps de métier tienne compte de la charge de
        // l'autre (le premier planifié ne la connaît pas à la première génération).
        var shared = db.TechnicianTrades.AsNoTracking().GroupBy(l => l.TechnicianId).Any(g => g.Count() > 1);
        for (var pass = 0; pass < (shared ? 2 : 1); pass++)
        {
        results.Clear();
        foreach (var trade in db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
        {
            var tasks = db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == trade.Id).OrderBy(t => t.NumeroMp).ThenBy(t => t.Id).ToList();
            var eligible = tasks.Where(t => MpMonths.Parse(t.Mois).Count > 0).ToList();

            var linked = db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == trade.Id).Select(l => l.TechnicianId).ToList();
            var team = db.Technicians.AsNoTracking().Where(t => !t.Inactif && linked.Contains(t.Id))
                .OrderBy(t => t.Ordre).ThenBy(t => t.Nom).ThenBy(t => t.Id).Select(t => t.Id).ToList();
            if (team.Count == 0) { results.Add(new PlanTradeResult(trade.Id, trade.Nom, 0, 0, tasks.Count - eligible.Count)); continue; }

            var known = eligible.Where(t => t.HeuresTheoriques is > 0).Select(t => t.HeuresTheoriques!.Value).ToList();
            var avgHours = known.Count > 0 ? known.Average() : 1.0; // durée manquante = moyenne du corps de métier
            var families = eligible.Select(t => t.Famille).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var ids = tasks.Select(t => t.Id).ToList();
            var current = db.PlanningAssignments.Where(a => a.Year == year && ids.Contains(a.TaskId)).ToList();
            var currentByKey = current.GroupBy(a => (a.TaskId, a.Month, a.Slot)).ToDictionary(g => g.Key, g => g.First().TechnicianId);

            var occs = new List<Occ>();
            var fixedIdx = new Dictionary<int, int>(); // passages à planification manuelle : technicien imposé, figé
            foreach (var t in eligible)
            {
                var slots = Math.Min(Math.Max(1, t.TechniciensRequis), team.Count);
                var fam = t.Famille.Length == 0 ? 0 : families.FindIndex(f => f.Equals(t.Famille, StringComparison.OrdinalIgnoreCase)) + 1;
                foreach (var m in MpMonths.Parse(t.Mois))
                    for (var s = 0; s < slots; s++)
                    {
                        if (t.PlanificationManuelle)
                        {
                            // technicien saisi ; à défaut l'affectation existante ; sinon le passage n'est pas planifié
                            var tech = manual != null && manual.TryGetValue((t.Id, m, s), out var chosen) ? chosen
                                : currentByKey.TryGetValue((t.Id, m, s), out var existing) ? existing : -1;
                            if (team.IndexOf(tech) is var fi and >= 0) fixedIdx[occs.Count] = fi; else continue;
                        }
                        occs.Add(new Occ(t.Id, m, s, fam, t.HeuresTheoriques is > 0 ? t.HeuresTheoriques!.Value : avgHours));
                    }
            }

            var baseline = Enumerable.Repeat(-1, occs.Count).ToArray();
            var locked = new bool[occs.Count];

            if (current.Count > 0)
            {
                // Même année : on garde ce qui existe (technicien encore dans l'équipe) ; mois commencés ou passés figés.
                var lockedMonths = year < today.Year ? 12 : year == today.Year ? today.Month : 0;
                var byKey = current.GroupBy(a => (a.TaskId, a.Month, a.Slot)).ToDictionary(g => g.Key, g => g.First().TechnicianId);
                for (var i = 0; i < occs.Count; i++)
                    if (byKey.TryGetValue((occs[i].TaskId, occs[i].Month, occs[i].Slot), out var tech) && team.IndexOf(tech) is var idx and >= 0)
                    {
                        baseline[i] = idx;
                        locked[i] = occs[i].Month <= lockedMonths;
                    }
            }
            else
            {
                // Nouvelle année : l'année précédente décalée d'un technicien (rotation).
                var previous = db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year - 1 && ids.Contains(a.TaskId)).ToList()
                    .GroupBy(a => (a.TaskId, a.Month, a.Slot)).ToDictionary(g => g.Key, g => g.First().TechnicianId);
                for (var i = 0; i < occs.Count; i++)
                    if (previous.TryGetValue((occs[i].TaskId, occs[i].Month, occs[i].Slot), out var tech) && team.IndexOf(tech) is var idx and >= 0)
                        baseline[i] = (idx + 1) % team.Count;
            }

            foreach (var (i, idx) in fixedIdx) { baseline[i] = idx; locked[i] = true; }

            // Charge déjà portée par ces techniciens dans les autres corps de métier cette année (nombre et heures par mois).
            var baseCount = new double[team.Count, 12];
            var baseHours = new double[team.Count, 12];
            foreach (var a in db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year && !ids.Contains(a.TaskId)).ToList())
            {
                var ti = team.IndexOf(a.TechnicianId);
                if (ti < 0 || a.Month is < 1 or > 12) continue;
                baseCount[ti, a.Month - 1]++;
                baseHours[ti, a.Month - 1] += hoursOf.GetValueOrDefault(a.TaskId, avgHours) / avgHours;
            }

            // Corps de métier lié : ses familles sont les mêmes, l'équilibre des familles est global (ce que ces techniciens font déjà
            // dans les MP de même famille de l'autre corps de métier compte dans leur part).
            var baseFam = new double[families.Count + 1, team.Count];
            if (trade.LinkedTradeId is { } linkedTrade)
            {
                var linkedTasks = db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == linkedTrade && t.Famille != "").ToDictionary(t => t.Id, t => t.Famille);
                foreach (var a in db.PlanningAssignments.AsNoTracking().Where(a => a.Year == year).ToList())
                {
                    if (!linkedTasks.TryGetValue(a.TaskId, out var famName)) continue;
                    var fi = families.FindIndex(f => f.Equals(famName, StringComparison.OrdinalIgnoreCase)) + 1;
                    var ti = team.IndexOf(a.TechnicianId);
                    if (fi > 0 && ti >= 0) baseFam[fi, ti]++;
                }
            }

            var past = db.PlanningAssignments.AsNoTracking().Where(a => a.Year < year && ids.Contains(a.TaskId)).ToList();
            var assign = new Balancer(occs, team.Count, avgHours, baseline, locked, PairHistory(past, team), TaskHistory(past, team), baseCount, baseHours, baseFam).Run();

            db.PlanningAssignments.RemoveRange(current);
            for (var i = 0; i < occs.Count; i++)
                db.PlanningAssignments.Add(new PlanningAssignment { TaskId = occs[i].TaskId, Year = year, Month = occs[i].Month, Slot = occs[i].Slot, TechnicianId = team[assign[i]] });
            results.Add(new PlanTradeResult(trade.Id, trade.Nom, team.Count, occs.Count, tasks.Count - eligible.Count));
            db.SaveChanges(); // le corps de métier suivant voit ces affectations
        }
        }
        return results;
    }

    /// <summary>Paires de techniciens déjà réunies sur une même MP les années précédentes (pour ne pas reformer le même binôme).</summary>
    private static List<(int Task, int Tech)> TaskHistory(List<PlanningAssignment> past, List<int> team) =>
        past.Select(a => (a.TaskId, team.IndexOf(a.TechnicianId))).Where(x => x.Item2 >= 0).ToList();

    private static List<(int Task, int A, int B)> PairHistory(List<PlanningAssignment> past, List<int> team)
    {
        var pairs = new List<(int, int, int)>();
        foreach (var g in past.GroupBy(a => (a.TaskId, a.Year, a.Month)))
        {
            var idx = g.Select(a => team.IndexOf(a.TechnicianId)).Where(i => i >= 0).Distinct().OrderBy(i => i).ToList();
            for (var x = 0; x < idx.Count; x++)
                for (var y = x + 1; y < idx.Count; y++) pairs.Add((g.Key.TaskId, idx[x], idx[y]));
        }
        return pairs;
    }

    internal sealed record Occ(int TaskId, int Month, int Slot, int Family, double Hours);

    /// <summary>Affectation par recherche locale déterministe : on place d'abord ce qui n'a pas de technicien (au moins coûteux),
    /// puis on déplace une occurrence tant que cela améliore l'équilibre de plus que le coût d'un changement.</summary>
    internal sealed class Balancer
    {
        private const double MovePenalty = 0.25;
        private readonly int _t, _families;
        private readonly Occ[] _o;
        private readonly double _avg;
        private readonly int[] _baseline;
        private readonly bool[] _locked;
        private readonly int[] _assign;
        private readonly double[,] _count, _hours, _fam;
        private readonly double[] _cy, _hy;
        private readonly List<int>[] _groups;
        private readonly int[] _groupOf;
        private readonly Dictionary<(int Task, int A, int B), int> _pairs = new();
        private double _pairCost; // somme des C(n,2) : chaque répétition d'une même paire sur une même MP coûte
        private const double PairWeight = 3;
        private const double MonthWeight = 3; // l'équilibre de chaque mois passe avant celui de l'année
        // Équilibre entre années : pour chaque MP, le nombre de fois que chaque technicien l'a faite (historique + année générée)
        // doit rester égal à 1 près (MP annuelle et 5 techniciens : une fois tous les 5 ans chacun).
        private const double TaskWeight = 1.5;
        private readonly Dictionary<int, int> _taskIdx = new();
        private readonly double[,] _tc;
        private readonly double[] _ts, _tsq;
        private double _taskCost;

        public Balancer(List<Occ> occs, int technicians, double avgHours, int[] baseline, bool[] locked,
            List<(int Task, int A, int B)> history, List<(int Task, int Tech)> taskHistory, double[,] baseCount, double[,] baseHours, double[,] baseFam)
        {
            _o = occs.ToArray(); _t = technicians; _avg = avgHours <= 0 ? 1 : avgHours; _baseline = baseline; _locked = locked;
            _assign = Enumerable.Repeat(-1, _o.Length).ToArray();
            _families = _o.Length == 0 ? 0 : _o.Max(x => x.Family);
            _count = new double[_t, 12]; _hours = new double[_t, 12]; _fam = new double[_families + 1, _t];
            _cy = new double[_t]; _hy = new double[_t];
            for (var t = 0; t < _t; t++)
                for (var m = 0; m < 12; m++)
                {
                    _count[t, m] = baseCount[t, m]; _hours[t, m] = baseHours[t, m];
                    _cy[t] += baseCount[t, m]; _hy[t] += baseHours[t, m];
                }
            for (var f = 1; f <= _families && f < baseFam.GetLength(0); f++)
                for (var t = 0; t < _t; t++) _fam[f, t] = baseFam[f, t];
            var keys = new Dictionary<(int, int), int>();
            _groupOf = new int[_o.Length];
            var groups = new List<List<int>>();
            for (var i = 0; i < _o.Length; i++)
            {
                var k = (_o[i].TaskId, _o[i].Month);
                if (!keys.TryGetValue(k, out var g)) { g = groups.Count; keys[k] = g; groups.Add(new List<int>()); }
                groups[g].Add(i); _groupOf[i] = g;
            }
            _groups = groups.ToArray();
            foreach (var (task, a, b) in history) BumpPair(task, a, b, +1);

            foreach (var o in _o) if (!_taskIdx.ContainsKey(o.TaskId)) _taskIdx[o.TaskId] = _taskIdx.Count;
            _tc = new double[_taskIdx.Count, _t]; _ts = new double[_taskIdx.Count]; _tsq = new double[_taskIdx.Count];
            foreach (var (task, tech) in taskHistory) if (_taskIdx.ContainsKey(task)) BumpTask(task, tech, +1);
        }

        private void BumpTask(int task, int t, int sign)
        {
            var k = _taskIdx[task];
            var before = _tsq[k] - _ts[k] * _ts[k] / _t;
            var x = _tc[k, t];
            _tsq[k] += (x + sign) * (x + sign) - x * x; _ts[k] += sign; _tc[k, t] = x + sign;
            _taskCost += _tsq[k] - _ts[k] * _ts[k] / _t - before;
        }

        public int[] Run()
        {
            for (var i = 0; i < _o.Length; i++)
                if (_baseline[i] >= 0) Put(i, _baseline[i], +1);

            for (var i = 0; i < _o.Length; i++)
            {
                if (_assign[i] >= 0) continue;
                var best = -1; var bestCost = double.MaxValue;
                for (var k = 0; k < _t; k++)
                {
                    var t = (i + k) % _t; // départ tournant : à égalité on ne favorise pas toujours le premier technicien
                    if (Conflict(i, t)) continue;
                    Put(i, t, +1); var c = Cost(); Put(i, t, -1);
                    if (c < bestCost - 1e-9) { bestCost = c; best = t; }
                }
                Put(i, best >= 0 ? best : 0, +1);
            }

            for (var pass = 0; pass < 100; pass++)
            {
                var moved = false;
                for (var i = 0; i < _o.Length; i++)
                {
                    if (_locked[i]) continue;
                    var cur = _assign[i];
                    var curCost = Cost() + Penalty(i, cur);
                    var best = cur; var bestCost = curCost;
                    Put(i, cur, -1);
                    for (var t = 0; t < _t; t++)
                    {
                        if (t == cur || Conflict(i, t)) continue;
                        Put(i, t, +1); var c = Cost() + Penalty(i, t); Put(i, t, -1);
                        if (c < bestCost - 1e-9) { bestCost = c; best = t; }
                    }
                    Put(i, best, +1);
                    if (best != cur) moved = true;
                }
                if (SwapWithinMonths()) moved = true;
                if (!moved) break;
            }
            return _assign;
        }

        /// <summary>Échange les techniciens de deux occurrences du même mois quand cela améliore l'équilibre entre années, les
        /// familles ou les binômes : le nombre de maintenances par mois et par technicien ne change pas, ce qu'un simple
        /// déplacement ne permet pas.</summary>
        private bool SwapWithinMonths()
        {
            var any = false;
            for (var m = 1; m <= 12; m++)
            {
                var idx = Enumerable.Range(0, _o.Length).Where(i => _o[i].Month == m && !_locked[i]).ToList();
                for (var x = 0; x < idx.Count; x++)
                    for (var y = x + 1; y < idx.Count; y++)
                    {
                        int i = idx[x], j = idx[y], a = _assign[i], b = _assign[j];
                        if (a == b) continue;
                        var before = Cost() + Penalty(i, a) + Penalty(j, b);
                        Put(i, a, -1); Put(j, b, -1);
                        var done = false;
                        if (!Conflict(i, b) && !Conflict(j, a))
                        {
                            Put(i, b, +1); Put(j, a, +1);
                            if (Cost() + Penalty(i, b) + Penalty(j, a) < before - 1e-9) done = true;
                            else { Put(i, b, -1); Put(j, a, -1); }
                        }
                        if (done) any = true;
                        else { Put(i, a, +1); Put(j, b, +1); }
                    }
            }
            return any;
        }

        private double Penalty(int i, int t) => _baseline[i] >= 0 && t != _baseline[i] ? MovePenalty : 0;

        private bool Conflict(int i, int t) => _groups[_groupOf[i]].Any(j => j != i && _assign[j] == t);

        private void Put(int i, int t, int sign)
        {
            var o = _o[i]; var h = o.Hours / _avg; var m = o.Month - 1;
            _count[t, m] += sign; _hours[t, m] += sign * h; _cy[t] += sign; _hy[t] += sign * h;
            if (o.Family > 0) _fam[o.Family, t] += sign;
            BumpTask(o.TaskId, t, sign);
            foreach (var j in _groups[_groupOf[i]])
                if (j != i && _assign[j] >= 0) BumpPair(o.TaskId, Math.Min(t, _assign[j]), Math.Max(t, _assign[j]), sign);
            _assign[i] = sign > 0 ? t : -1;
        }

        private void BumpPair(int task, int a, int b, int sign)
        {
            var key = (task, a, b);
            _pairs.TryGetValue(key, out var n);
            _pairCost += sign > 0 ? n : -(n - 1);
            _pairs[key] = n + sign;
        }

        private static double Spread(double sum, double sumSq, int n) => sumSq - sum * sum / n;

        /// <summary>Écart d'équilibre : par mois (nombre et heures), sur l'année, et par famille (poids double).</summary>
        private double Cost()
        {
            double c = 0;
            for (var m = 0; m < 12; m++)
            {
                double s = 0, s2 = 0, h = 0, h2 = 0;
                for (var t = 0; t < _t; t++) { var x = _count[t, m]; var y = _hours[t, m]; s += x; s2 += x * x; h += y; h2 += y * y; }
                c += MonthWeight * (Spread(s, s2, _t) + Spread(h, h2, _t));
            }
            double ys = 0, ys2 = 0, hs = 0, hs2 = 0;
            for (var t = 0; t < _t; t++) { ys += _cy[t]; ys2 += _cy[t] * _cy[t]; hs += _hy[t]; hs2 += _hy[t] * _hy[t]; }
            c += Spread(ys, ys2, _t) + 0.5 * Spread(hs, hs2, _t);
            for (var f = 1; f <= _families; f++)
            {
                double s = 0, s2 = 0;
                for (var t = 0; t < _t; t++) { s += _fam[f, t]; s2 += _fam[f, t] * _fam[f, t]; }
                c += 2 * Spread(s, s2, _t);
            }
            return c + PairWeight * _pairCost + TaskWeight * _taskCost;
        }
    }
}
