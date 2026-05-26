using Mssql2PostgresqlMigrator.Inspection.Models;

namespace Mssql2PostgresqlMigrator.Dependency;

public sealed record TableOrder(List<TableDef> OrderedTables, List<HashSet<string>> Cycles);

public sealed class DependencyResolver
{
    /// <summary>
    /// Returns tables sorted so that parents precede children where possible.
    /// Cycles (incl. self-loops) collapse into SCCs; tables inside a cycle keep arbitrary internal order.
    /// FK constraints will be created AFTER all data is loaded, so cycle-internal order is irrelevant.
    /// </summary>
    public TableOrder Resolve(List<TableDef> tables)
    {
        var nameOf = new Dictionary<TableDef, string>();
        var byName = new Dictionary<string, TableDef>();
        foreach (var t in tables)
        {
            var key = t.QualifiedName;
            nameOf[t] = key;
            byName[key] = t;
        }

        // Build graph: edge child -> parent (child depends on parent).
        var adj = new Dictionary<string, HashSet<string>>();
        foreach (var t in tables) adj[nameOf[t]] = new HashSet<string>();
        foreach (var t in tables)
        {
            foreach (var fk in t.ForeignKeys)
            {
                var parent = $"{fk.ReferencedSchema}.{fk.ReferencedTable}";
                if (byName.ContainsKey(parent))
                {
                    adj[nameOf[t]].Add(parent);
                }
            }
        }

        var sccs = TarjanScc(adj);
        var cycles = sccs.Where(s => s.Count > 1 || HasSelfLoop(adj, s)).ToList();

        // Build condensation DAG and Kahn's on supernodes.
        var sccIndex = new Dictionary<string, int>();
        for (int i = 0; i < sccs.Count; i++)
            foreach (var n in sccs[i]) sccIndex[n] = i;

        var sccAdj = new Dictionary<int, HashSet<int>>();
        var inDeg = new Dictionary<int, int>();
        for (int i = 0; i < sccs.Count; i++) { sccAdj[i] = new(); inDeg[i] = 0; }
        foreach (var (node, parents) in adj)
        {
            var from = sccIndex[node];
            foreach (var p in parents)
            {
                var to = sccIndex[p];
                if (from == to) continue;
                if (sccAdj[from].Add(to)) inDeg[to]++;
            }
        }

        // Topo so that parents come first → process nodes with no outgoing edges (in condensation) by
        // reversing: a child has edges to parents; we want parents first → start from nodes whose parents
        // are already emitted. Simpler: classic Kahn with reversed edges.
        var revAdj = new Dictionary<int, HashSet<int>>();
        var revInDeg = new Dictionary<int, int>();
        for (int i = 0; i < sccs.Count; i++) { revAdj[i] = new(); revInDeg[i] = 0; }
        foreach (var (from, tos) in sccAdj)
            foreach (var to in tos)
                if (revAdj[to].Add(from)) revInDeg[from]++;

        var queue = new Queue<int>(Enumerable.Range(0, sccs.Count).Where(i => revInDeg[i] == 0));
        var order = new List<int>();
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            order.Add(n);
            foreach (var m in revAdj[n])
            {
                if (--revInDeg[m] == 0) queue.Enqueue(m);
            }
        }

        var ordered = new List<TableDef>();
        foreach (var idx in order)
            foreach (var name in sccs[idx])
                ordered.Add(byName[name]);

        return new TableOrder(ordered, cycles);
    }

    private static bool HasSelfLoop(Dictionary<string, HashSet<string>> adj, HashSet<string> scc)
    {
        if (scc.Count != 1) return false;
        var only = scc.Single();
        return adj[only].Contains(only);
    }

    private static List<HashSet<string>> TarjanScc(Dictionary<string, HashSet<string>> adj)
    {
        var index = 0;
        var stack = new Stack<string>();
        var onStack = new HashSet<string>();
        var indices = new Dictionary<string, int>();
        var lowlink = new Dictionary<string, int>();
        var result = new List<HashSet<string>>();

        void StrongConnect(string v)
        {
            indices[v] = index;
            lowlink[v] = index;
            index++;
            stack.Push(v);
            onStack.Add(v);

            foreach (var w in adj[v])
            {
                if (!indices.ContainsKey(w))
                {
                    StrongConnect(w);
                    lowlink[v] = Math.Min(lowlink[v], lowlink[w]);
                }
                else if (onStack.Contains(w))
                {
                    lowlink[v] = Math.Min(lowlink[v], indices[w]);
                }
            }

            if (lowlink[v] == indices[v])
            {
                var scc = new HashSet<string>();
                string w;
                do
                {
                    w = stack.Pop();
                    onStack.Remove(w);
                    scc.Add(w);
                } while (w != v);
                result.Add(scc);
            }
        }

        foreach (var v in adj.Keys)
        {
            if (!indices.ContainsKey(v)) StrongConnect(v);
        }
        return result;
    }
}
