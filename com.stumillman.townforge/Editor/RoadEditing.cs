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
        public static RoadPath AddRoad(TownGenerationState state, RoadClass roadClass, float2 first)
        {
            Undo.RecordObject(state, "Add road");
            var path = state.roadLayout.AddPath(roadClass);
            if (path != null)
            {
                path.knots.Add(new RoadKnot(first));
            }

            Changed(state);
            return path;
        }

        /// <summary>Adds a point at the start or the end of a road.</summary>
        public static void AppendKnot(TownGenerationState state, RoadPath path, float2 point, bool atStart)
        {
            Undo.RecordObject(state, "Add road point");
            path.knots.Insert(atStart ? 0 : path.knots.Count, new RoadKnot(point));
            Changed(state);
        }

        /// <summary>Inserts a point before knot <paramref name="index"/>.</summary>
        public static void InsertKnot(TownGenerationState state, RoadPath path, int index, float2 point)
        {
            Undo.RecordObject(state, "Insert road point");
            path.knots.Insert(math.clamp(index, 0, path.knots.Count), new RoadKnot(point));
            Changed(state);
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
