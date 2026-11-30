// Layout of the version tree: each commit gets a lane (a column). Lines go from a commit to its parents.
// The rows are in display order, newest first. A lane stays in one column until its line ends.
using System;
using System.Collections.Generic;
using System.Linq;

namespace SolidWorksGit
{
    /// <summary>One line between a row and the next row.</summary>
    public struct GraphEdge
    {
        public int From;      // lane at the upper row
        public int To;        // lane at the lower row
        public bool FromNode; // the line starts at the node of the upper row
        public bool ToNode;   // the line ends at the node of the lower row
        public int Color;     // color index
        public bool Dashed;   // the line from "Now" to the current version
    }

    public sealed class GraphRow
    {
        public int Lane;
        public int Color;
        public readonly List<GraphEdge> Down = new List<GraphEdge>();
    }

    public static class GraphLayout
    {
        public const string NowHash = "NOW";

        /// <summary>Gives one GraphRow for each item. hashes[i] and parents[i] describe row i.
        /// Parents that are not in the list are ignored. Returns the number of lanes.</summary>
        public static int Compute(IList<string> hashes, IList<string[]> parents, out List<GraphRow> rows)
        {
            rows = new List<GraphRow>();
            var present = new HashSet<string>(hashes);
            var lanes = new List<string>();   // the hash that each lane waits for; null = free
            var colors = new List<int>();
            int nextColor = 0;
            int maxLanes = 1;

            for (int i = 0; i < hashes.Count; i++)
            {
                string h = hashes[i];
                var waiting = new List<int>();
                for (int k = 0; k < lanes.Count; k++)
                    if (lanes[k] == h) waiting.Add(k);

                int lane;
                if (waiting.Count > 0)
                {
                    lane = waiting[0];
                }
                else
                {
                    lane = Free(lanes, colors);
                    colors[lane] = nextColor++;
                }
                foreach (int k in waiting)
                    if (k != lane) lanes[k] = null;   // these lines end at this node

                var row = new GraphRow { Lane = lane, Color = colors[lane] };
                rows.Add(row);

                string[] ps = (parents[i] ?? new string[0]).Where(present.Contains).Distinct().ToArray();
                var newLanes = new HashSet<int>();        // lanes that start at this node (extra parents)
                var joinLanes = new List<int>();           // lanes that already wait for an extra parent
                lanes[lane] = ps.Length > 0 ? ps[0] : null;
                for (int j = 1; j < ps.Length; j++)
                {
                    int existing = lanes.IndexOf(ps[j]);
                    if (existing >= 0)
                    {
                        joinLanes.Add(existing);
                    }
                    else
                    {
                        int nl = Free(lanes, colors);
                        lanes[nl] = ps[j];
                        colors[nl] = nextColor++;
                        newLanes.Add(nl);
                    }
                }
                maxLanes = Math.Max(maxLanes, lanes.Count);

                // The lines between this row and the next row.
                string next = i + 1 < hashes.Count ? hashes[i + 1] : null;
                int nextLane = next != null ? lanes.IndexOf(next) : -1;  // the next node takes the first lane that waits for it
                for (int k = 0; k < lanes.Count; k++)
                {
                    if (lanes[k] == null) continue;
                    bool fromNode = k == lane || newLanes.Contains(k);
                    bool toNode = next != null && lanes[k] == next;
                    row.Down.Add(new GraphEdge
                    {
                        From = fromNode ? lane : k,
                        To = toNode ? nextLane : k,
                        FromNode = fromNode,
                        ToNode = toNode,
                        Color = colors[k],
                        Dashed = h == NowHash && k == lane,
                    });
                }
                foreach (int k in joinLanes)
                {
                    bool toNode = next != null && lanes[k] == next;
                    row.Down.Add(new GraphEdge
                    {
                        From = lane,
                        To = toNode ? nextLane : k,
                        FromNode = true,
                        ToNode = toNode,
                        Color = colors[k],
                    });
                }
            }
            return maxLanes;
        }

        static int Free(List<string> lanes, List<int> colors)
        {
            int i = lanes.IndexOf(null);
            if (i >= 0) return i;
            lanes.Add(null);
            colors.Add(0);
            return lanes.Count - 1;
        }
    }
}
