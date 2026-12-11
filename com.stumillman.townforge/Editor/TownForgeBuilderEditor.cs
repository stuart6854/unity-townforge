using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Temporary v1 workflow UI on the builder: area and stage settings, hand-drawn roads, stage
    /// buttons, lot selection and per-lot actions, and scene handles for the area polygons and roads.
    /// </summary>
    [CustomEditor(typeof(TownForgeBuilder))]
    public class TownForgeBuilderEditor : UnityEditor.Editor
    {
        private int _selectedLotId = -1;
        private int _selectedBlockId = -1;
        private bool _editAreas;
        private readonly RoadSceneTool _roads = new();
        private SerializedObject _stateObject;

        private TownForgeBuilder Builder => (TownForgeBuilder)target;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var state = Builder.State;
            if (state == null)
            {
                EditorGUILayout.HelpBox("Assign a Town Generation State asset, or create one.", MessageType.Info);
                if (GUILayout.Button("Create State Asset"))
                {
                    CreateStateAsset();
                }

                return;
            }

            var generator = CreateGenerator(state);
            EditorGUILayout.Space();
            DrawSettings(state, generator);
            EditorGUILayout.Space();
            _roads.RepaintInspector ??= Repaint;
            _roads.DrawInspector(state);
            EditorGUILayout.Space();
            DrawStages(generator);
            EditorGUILayout.Space();
            DrawSelectedBlock(state, generator);
            EditorGUILayout.Space();
            DrawSelectedLot(state, generator);
        }

        private TownGenerator CreateGenerator(TownGenerationState state)
        {
            var generator = Builder.CreateGenerator();
            generator.BeforeChange += label => Undo.RecordObject(state, label);
            return generator;
        }

        private void DrawSettings(TownGenerationState state, TownGenerator generator)
        {
            if (_stateObject == null || _stateObject.targetObject != state)
            {
                _stateObject = new SerializedObject(state);
            }

            _stateObject.Update();
            EditorGUILayout.LabelField("Town", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            _editAreas = EditorGUILayout.Toggle(new GUIContent("Edit Areas In Scene", "Show handles to move the points of the bounds, ignore areas and districts."), _editAreas);
            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
            }

            if (DrawProperties("bounds", "ignoreAreas", "roadSettings"))
            {
                generator.MarkStale(StageId.Roads);
            }

            if (DrawProperties("roadKit"))
            {
                Builder.RebuildGenerated();
                SceneView.RepaintAll();
            }

            if (DrawProperties("defaultProfile", "districts"))
            {
                generator.MarkStale(StageId.Lots);
            }

            if (GUILayout.Button(new GUIContent("Add District", "Adds an 80 x 80 m district at the centre of the bounds. Move its points with Edit Areas In Scene.")))
            {
                Undo.RecordObject(state, "Add district");
                var district = new District { name = $"District {state.districts.Count + 1}", profile = state.defaultProfile };
                float2 centre = state.bounds != null && state.bounds.points.Count > 0 ? Polygon2D.Centroid(state.bounds.points) : float2.zero;
                for (int i = 0; i < district.area.points.Count; i++)
                {
                    district.area.points[i] += centre;
                }

                state.districts.Add(district);
                generator.MarkStale(StageId.Lots);
                _editAreas = true;
                EditorUtility.SetDirty(state);
                _stateObject.Update();
                SceneView.RepaintAll();
            }

        }

        private bool DrawProperties(params string[] names)
        {
            EditorGUI.BeginChangeCheck();
            foreach (var name in names)
            {
                EditorGUILayout.PropertyField(_stateObject.FindProperty(name), true);
            }

            if (!EditorGUI.EndChangeCheck())
            {
                return false;
            }

            _stateObject.ApplyModifiedProperties();
            return true;
        }

        private void DrawStages(TownGenerator generator)
        {
            EditorGUILayout.LabelField("Stages", EditorStyles.boldLabel);

            foreach (StageId id in Enum.GetValues(typeof(StageId)))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    if (!generator.HasStage(id))
                    {
                        EditorGUILayout.LabelField(id.ToString(), "Not implemented yet");
                        continue;
                    }

                    var status = generator.GetStatus(id);
                    EditorGUILayout.LabelField(id.ToString(), status.ToString(), EditorStyles.boldLabel);

                    EditorGUI.BeginChangeCheck();
                    long seed = EditorGUILayout.LongField("Seed", generator.GetSeed(id));
                    if (EditorGUI.EndChangeCheck())
                    {
                        generator.SetSeed(id, (uint)Math.Clamp(seed, 1L, uint.MaxValue));
                        EditorUtility.SetDirty(Builder.State);
                    }

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(!generator.CanGenerate(id)))
                        {
                            if (GUILayout.Button("Generate"))
                            {
                                // A stale stage had its inputs or settings changed, so its own edits are at risk too.
                                RunGenerate(generator, id, status == StageStatus.Stale, () => generator.Generate(id));
                            }

                            if (GUILayout.Button("Re-roll"))
                            {
                                RunGenerate(generator, id, true, () => generator.Reroll(id));
                            }
                        }

                        using (new EditorGUI.DisabledScope(!generator.CanAccept(id)))
                        {
                            if (GUILayout.Button("Accept"))
                            {
                                Apply(() => generator.Accept(id));
                            }
                        }

                        using (new EditorGUI.DisabledScope(status != StageStatus.Accepted))
                        {
                            if (GUILayout.Button("Unaccept"))
                            {
                                Apply(() => generator.Unaccept(id));
                            }
                        }

                        using (new EditorGUI.DisabledScope(status == StageStatus.Empty))
                        {
                            if (GUILayout.Button("Clear"))
                            {
                                Apply(() => generator.Clear(id));
                            }
                        }
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Replay All", "Rebuild every stage from the saved seeds and edits.")))
                {
                    Apply(generator.Replay);
                }

                if (GUILayout.Button(new GUIContent("Rebuild Scene Objects", "Recreate the generated GameObjects from the saved state.")))
                {
                    Apply(() => { });
                }
            }
        }

        private void DrawSelectedBlock(TownGenerationState state, TownGenerator generator)
        {
            EditorGUILayout.LabelField("Selected Block", EditorStyles.boldLabel);
            var block = state.blocks.Find(b => b.id == _selectedBlockId);
            if (block == null)
            {
                EditorGUILayout.LabelField("Click a block marker (circle) in the Scene view to select it.", EditorStyles.miniLabel);
                return;
            }

            int roadEdges = block.roadEdges.FindAll(isRoad => isRoad).Count;
            EditorGUILayout.LabelField("Block", $"#{block.id}   {block.outline.Count} corners, {roadEdges} road edges, {block.frontages.Count} frontages, {block.holes.Count} holes");

            bool canEdit = generator.GetStatus(StageId.Roads) == StageStatus.Generated;
            using (new EditorGUI.DisabledScope(!canEdit))
            {
                EditorGUI.BeginChangeCheck();
                var kind = (BlockKind)EditorGUILayout.EnumPopup(new GUIContent("Kind", "Needs the Roads stage generated but not accepted. Only Normal blocks get lots."), block.kind);
                if (EditorGUI.EndChangeCheck())
                {
                    int blockId = block.id;
                    float2 centroid = block.Centroid;
                    Apply(() =>
                    {
                        Undo.RecordObject(state, "Change block kind");
                        state.blockOverrides.RemoveAll(edit => edit.blockId == blockId);
                        state.blockOverrides.Add(new BlockOverride { blockId = blockId, centroid = centroid, kind = kind });
                        state.blocks.Find(b => b.id == blockId).kind = kind;
                        generator.MarkStale(StageId.Lots);
                    });
                }
            }
        }

        private void DrawSelectedLot(TownGenerationState state, TownGenerator generator)
        {
            EditorGUILayout.LabelField("Selected Lot", EditorStyles.boldLabel);
            var lot = state.lots.Find(l => l.id == _selectedLotId);
            if (lot == null)
            {
                EditorGUILayout.LabelField("Click a lot marker in the Scene view to select it.", EditorStyles.miniLabel);
                return;
            }

            EditorGUILayout.LabelField("Lot", $"#{lot.id}   {lot.frontageWidth:0.#} x {lot.depth:0.#} m");
            string districtName = lot.districtIndex >= 0 && lot.districtIndex < state.districts.Count ? state.districts[lot.districtIndex].name : "(default)";
            var profile = state.GetProfile(lot.districtIndex);
            EditorGUILayout.LabelField("District", $"{districtName}   profile: {(profile != null ? profile.name : "none")}");
            EditorGUILayout.LabelField("Tags", lot.tags.Count > 0 ? string.Join(", ", lot.tags) : "-");

            bool canEditLots = generator.GetStatus(StageId.Lots) == StageStatus.Generated && generator.CanGenerate(StageId.Lots);
            using (new EditorGUI.DisabledScope(!canEditLots))
            {
                if (GUILayout.Button(new GUIContent("Delete Lot", "Needs the Lots stage generated but not accepted.")))
                {
                    int lotId = lot.id;
                    float2 centroid = lot.Centroid;
                    RunGenerate(generator, StageId.Lots, false, () =>
                    {
                        Undo.RecordObject(state, "Delete lot");
                        state.lotOverrides.Add(new LotOverride { lotId = lotId, centroid = centroid, kind = LotOverrideKind.Delete });
                        generator.Generate(StageId.Lots);
                        _selectedLotId = -1;
                    });
                }
            }

            DrawLotBuilding(state, generator, lot);
            DrawLotDressing(state, generator, lot);
        }

        private void DrawLotBuilding(TownGenerationState state, TownGenerator generator, Lot lot)
        {
            var record = state.buildings.Find(b => b.lotId == lot.id);
            if (record == null)
            {
                return;
            }

            EditorGUI.BeginChangeCheck();
            bool locked = EditorGUILayout.Toggle(new GUIContent("Lock Building", "Locked buildings are kept when the stage regenerates."), record.locked);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(state, locked ? "Lock building" : "Unlock building");
                record.locked = locked;
                EditorUtility.SetDirty(state);
            }

            EditorGUILayout.LabelField("Re-rolls", record.rerollCount.ToString());

            bool canReroll = generator.GetStatus(StageId.Buildings) == StageStatus.Generated && !record.locked;
            using (new EditorGUI.DisabledScope(!canReroll))
            {
                if (GUILayout.Button(new GUIContent("Re-roll Building", "Needs the Buildings stage generated but not accepted.")))
                {
                    int lotId = lot.id;
                    Apply(() =>
                    {
                        Undo.RecordObject(state, "Re-roll building");
                        new LotBuildingStage().RerollLot(state, lotId);
                    });
                }
            }
        }

        private void DrawLotDressing(TownGenerationState state, TownGenerator generator, Lot lot)
        {
            var record = state.dressing.Find(d => d.lotId == lot.id);
            if (record == null)
            {
                return;
            }

            EditorGUILayout.Space(4f);
            EditorGUI.BeginChangeCheck();
            bool locked = EditorGUILayout.Toggle(new GUIContent("Lock Dressing", "Locked lots keep their paths and props when the stage regenerates."), record.locked);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(state, locked ? "Lock dressing" : "Unlock dressing");
                record.locked = locked;
                EditorUtility.SetDirty(state);
            }

            EditorGUILayout.LabelField("Dressing", $"{record.strips.Count} paths, {record.pieces.Count + record.boundaryPieces.Count} props   re-rolls: {record.rerollCount}");

            bool canReroll = generator.GetStatus(StageId.Dressing) == StageStatus.Generated && !record.locked;
            using (new EditorGUI.DisabledScope(!canReroll))
            {
                if (GUILayout.Button(new GUIContent("Re-roll Dressing", "Paths, driveway and yard props. Needs the Dressing stage generated but not accepted.")))
                {
                    int lotId = lot.id;
                    Apply(() =>
                    {
                        Undo.RecordObject(state, "Re-roll dressing");
                        new LotDressingStage().RerollLot(state, lotId);
                    });
                }
            }
        }

        private void RunGenerate(TownGenerator generator, StageId id, bool includeStageEdits, Action action)
        {
            if (generator.WouldDiscardDesignerEdits(id, includeStageEdits) &&
                !EditorUtility.DisplayDialog(
                    "TownForge",
                    $"Regenerating {id} may discard designer edits (deleted or edited lots, re-rolled or locked buildings or dressing). Continue?",
                    "Continue",
                    "Cancel"))
            {
                GUIUtility.ExitGUI();
                return;
            }

            Apply(action);
        }

        private void Apply(Action action)
        {
            var state = Builder.State;
            action();
            EditorUtility.SetDirty(state);
            Builder.RebuildGenerated();
            EditorSceneManager.MarkSceneDirty(Builder.gameObject.scene);
            _stateObject?.Update();
            SceneView.RepaintAll();
            // Buttons can change the layout mid-draw; stop this GUI pass cleanly.
            GUIUtility.ExitGUI();
        }

        private void CreateStateAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create Town Generation State", "TownGenerationState", "asset", "Choose where to save the state asset.");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var asset = CreateInstance<TownGenerationState>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();

            serializedObject.Update();
            serializedObject.FindProperty("_state").objectReferenceValue = asset;
            serializedObject.ApplyModifiedProperties();
        }

        private void OnSceneGUI()
        {
            var state = Builder.State;
            if (state == null)
            {
                return;
            }

            using (new Handles.DrawingScope(Builder.transform.localToWorldMatrix))
            {
                if (_editAreas)
                {
                    bool changed = state.bounds != null && EditPolygon(state, state.bounds.points, Color.yellow);
                    foreach (var area in state.ignoreAreas)
                    {
                        if (area != null)
                        {
                            changed |= EditPolygon(state, area.points, new Color(1f, 0.3f, 0.3f));
                        }
                    }

                    if (changed)
                    {
                        CreateGenerator(state).MarkStale(StageId.Roads);
                        Repaint();
                    }

                    bool districtsChanged = false;
                    for (int i = 0; i < state.districts.Count; i++)
                    {
                        var district = state.districts[i];
                        if (district?.area != null)
                        {
                            districtsChanged |= EditPolygon(state, district.area.points, DistrictUtil.GetColor(i));
                        }
                    }

                    if (districtsChanged)
                    {
                        CreateGenerator(state).MarkStale(StageId.Lots);
                        Repaint();
                    }
                }

                _roads.OnSceneGUI(state, Builder.transform);
                if (_roads.Enabled && Event.current.type == EventType.Used)
                {
                    Repaint();
                }

                DrawBlockHandles(state);
                DrawLotHandles(state);
            }
        }

        private void DrawBlockHandles(TownGenerationState state)
        {
            var up = Quaternion.LookRotation(Vector3.up);
            foreach (var block in state.blocks)
            {
                if (block.outline.Count == 0)
                {
                    continue;
                }

                float2 centroid = block.Centroid;
                float height = 0f;
                foreach (var point in block.outline)
                {
                    height += point.y;
                }

                var centre = new Vector3(centroid.x, height / block.outline.Count + 0.3f, centroid.y);
                float size = HandleUtility.GetHandleSize(centre) * 0.07f;
                bool selected = block.id == _selectedBlockId;

                Handles.color = selected ? Color.yellow : TownForgeBuilder.GetBlockColor(block.kind);
                if (Handles.Button(centre, up, size, size * 1.5f, Handles.CircleHandleCap))
                {
                    _selectedBlockId = block.id;
                    Repaint();
                }

                if (selected)
                {
                    var loop = new Vector3[block.outline.Count + 1];
                    for (int i = 0; i < block.outline.Count; i++)
                    {
                        loop[i] = (Vector3)block.outline[i] + new Vector3(0f, 0.3f, 0f);
                    }

                    loop[^1] = loop[0];
                    Handles.DrawAAPolyLine(5f, loop);
                }
            }
        }

        private static bool EditPolygon(TownGenerationState state, List<float2> points, Color color)
        {
            bool changed = false;
            Handles.color = color;
            for (int i = 0; i < points.Count; i++)
            {
                var position = new Vector3(points[i].x, 0f, points[i].y);
                float size = HandleUtility.GetHandleSize(position) * 0.08f;

                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.FreeMoveHandle(position, size, Vector3.zero, Handles.DotHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(state, "Move area point");
                    points[i] = new float2(moved.x, moved.z);
                    EditorUtility.SetDirty(state);
                    changed = true;
                }
            }

            return changed;
        }

        private void DrawLotHandles(TownGenerationState state)
        {
            var up = Quaternion.LookRotation(Vector3.up);
            foreach (var lot in state.lots)
            {
                if (lot.outline.Count == 0)
                {
                    continue;
                }

                Vector3 centre = Vector3.zero;
                foreach (var point in lot.outline)
                {
                    centre += (Vector3)point;
                }

                centre = centre / lot.outline.Count + new Vector3(0f, 0.2f, 0f);
                float size = HandleUtility.GetHandleSize(centre) * 0.05f;
                bool selected = lot.id == _selectedLotId;

                Handles.color = selected ? Color.yellow : new Color(0.3f, 0.9f, 1f);
                if (Handles.Button(centre, up, size, size * 1.5f, Handles.RectangleHandleCap))
                {
                    _selectedLotId = lot.id;
                    Repaint();
                }

                if (selected)
                {
                    var loop = new Vector3[lot.outline.Count + 1];
                    for (int i = 0; i < lot.outline.Count; i++)
                    {
                        loop[i] = (Vector3)lot.outline[i] + new Vector3(0f, 0.25f, 0f);
                    }

                    loop[^1] = loop[0];
                    Handles.DrawAAPolyLine(4f, loop);
                }
            }
        }
    }
}
