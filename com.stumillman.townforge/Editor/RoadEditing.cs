using Unity.Mathematics;
using UnityEditor;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Edits to the hand-drawn roads in a state: each one is undoable, dirties the state and marks
    /// the Roads stage (and everything after it) stale. Used by the builder's scene tools.
    /// </summary>
    public static class RoadEditing
    {
        /// <summary>Starts a road at a point. Null when the state has used all hand-drawn road ids.</summary>
        public static RoadPath AddRoad(TownGenerationState state, RoadClass roadClass, float2 first, KnotMode mode = KnotMode.Corner)
        {
            Undo.RecordObject(state, "Add road");
            var path = state.roadLayout.AddPath(roadClass);
            if (path != null)
            {
                path.knots.Add(new RoadKnot(first) { mode = mode });
            }

            Changed(state);
            return path;
        }

        /// <summary>Adds a point at the start or the end of a road, shaped like the end it extends.</summary>
        public static void AppendKnot(TownGenerationState state, RoadPath path, float2 point, bool atStart)
        {
            Undo.RecordObject(state, "Add road point");
            var mode = path.knots.Count > 0 ? Plain(path.knots[atStart ? 0 : path.knots.Count - 1].mode) : KnotMode.Corner;
            path.knots.Insert(atStart ? 0 : path.knots.Count, new RoadKnot(point) { mode = mode });
            Changed(state);
        }

        /// <summary>Inserts a point before knot <paramref name="index"/>, smooth if either neighbour is.</summary>
        public static void InsertKnot(TownGenerationState state, RoadPath path, int index, float2 point)
        {
            Undo.RecordObject(state, "Insert road point");
            index = math.clamp(index, 0, path.knots.Count);
            bool smooth = (index > 0 && path.knots[index - 1].mode != KnotMode.Corner) || (index < path.knots.Count && path.knots[index].mode != KnotMode.Corner);
            path.knots.Insert(index, new RoadKnot(point) { mode = smooth ? KnotMode.Auto : KnotMode.Corner });
            Changed(state);
        }

        /// <summary>
        /// Changes how the road passes through a knot. Switching to Bezier starts the tangents from
        /// the curve as it was, so the road doesn't jump.
        /// </summary>
        public static void SetKnotMode(TownGenerationState state, RoadPath path, int index, KnotMode mode)
        {
            Undo.RecordObject(state, "Change road point shape");
            SetMode(path, index, mode);
            Changed(state);
        }

        /// <summary>Makes every point of a road smooth (Auto) or a corner.</summary>
        public static void SetAllKnotModes(TownGenerationState state, RoadPath path, KnotMode mode)
        {
            Undo.RecordObject(state, mode == KnotMode.Corner ? "Straighten road" : "Smooth road");
            for (int i = 0; i < path.knots.Count; i++)
            {
                SetMode(path, i, mode);
            }

            Changed(state);
        }

        /// <summary>Sets a Bezier knot's outgoing tangent; the incoming one mirrors it, keeping its own length.</summary>
        public static void SetTangentOut(TownGenerationState state, RoadPath path, int index, float2 tangentOut)
        {
            Undo.RecordObject(state, "Move road handle");
            var knot = path.knots[index];
            float inLength = math.length(knot.tangentIn.xz);
            knot.tangentOut = new float3(tangentOut.x, 0f, tangentOut.y);
            knot.tangentIn = new float3(-math.normalizesafe(tangentOut).x, 0f, -math.normalizesafe(tangentOut).y) * inLength;
            path.knots[index] = knot;
            Changed(state);
        }

        /// <summary>Sets a Bezier knot's incoming tangent; the outgoing one mirrors it, keeping its own length.</summary>
        public static void SetTangentIn(TownGenerationState state, RoadPath path, int index, float2 tangentIn)
        {
            Undo.RecordObject(state, "Move road handle");
            var knot = path.knots[index];
            float outLength = math.length(knot.tangentOut.xz);
            knot.tangentIn = new float3(tangentIn.x, 0f, tangentIn.y);
            knot.tangentOut = new float3(-math.normalizesafe(tangentIn).x, 0f, -math.normalizesafe(tangentIn).y) * outLength;
            path.knots[index] = knot;
            Changed(state);
        }

        private static void SetMode(RoadPath path, int index, KnotMode mode)
        {
            var knot = path.knots[index];
            if (mode == KnotMode.Bezier && knot.mode != KnotMode.Bezier)
            {
                // Start from the smooth curve's handles (or a third of the way to the neighbours).
                var smooth = new System.Collections.Generic.List<RoadKnot>(path.knots);
                var auto = knot;
                auto.mode = KnotMode.Auto;
                smooth[index] = auto;
                float2 handleOut = RoadCurve.OutHandle(smooth, index);
                float2 handleIn = RoadCurve.InHandle(smooth, index);
                if (index == 0)
                {
                    handleIn = -handleOut;
                }
                else if (index == path.knots.Count - 1)
                {
                    handleOut = -handleIn;
                }

                knot.tangentOut = new float3(handleOut.x, 0f, handleOut.y);
                knot.tangentIn = new float3(handleIn.x, 0f, handleIn.y);
            }

            knot.mode = mode;
            path.knots[index] = knot;
        }

        /// <summary>New points are smooth after a smooth point (Auto, not Bezier: no handles to set).</summary>
        private static KnotMode Plain(KnotMode mode)
        {
            return mode == KnotMode.Corner ? KnotMode.Corner : KnotMode.Auto;
        }

        public static void MoveKnot(TownGenerationState state, RoadPath path, int index, float2 point)
        {
            Undo.RecordObject(state, "Move road point");
            var knot = path.knots[index];
            knot.position = new float3(point.x, 0f, point.y);
            path.knots[index] = knot;
            Changed(state);
        }

        /// <summary>Removes a point. A road left with fewer than two points is removed.</summary>
        public static void DeleteKnot(TownGenerationState state, RoadPath path, int index)
        {
            Undo.RecordObject(state, "Delete road point");
            path.knots.RemoveAt(index);
            if (path.knots.Count < 2)
            {
                state.roadLayout.handDrawn.Remove(path);
            }

            Changed(state);
        }

        public static void DeleteRoad(TownGenerationState state, RoadPath path)
        {
            Undo.RecordObject(state, "Delete road");
            state.roadLayout.handDrawn.Remove(path);
            Changed(state);
        }

        public static void SetClass(TownGenerationState state, RoadPath path, RoadClass roadClass)
        {
            Undo.RecordObject(state, "Change road class");
            path.roadClass = roadClass;
            Changed(state);
        }

        public static void SetWidth(TownGenerationState state, RoadPath path, float widthOverride)
        {
            Undo.RecordObject(state, "Change road width");
            path.widthOverride = math.max(0f, widthOverride);
            Changed(state);
        }

        private static void Changed(TownGenerationState state)
        {
            EditorUtility.SetDirty(state);
            new TownGenerator(state, TownForgeStages.CreateDefault()).MarkStale(StageId.Roads);
        }
    }
}
