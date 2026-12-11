using System;
using System.Collections.Generic;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Runs the stages in order and keeps each stage's status in the state:
    /// a stage can only run once every earlier stage is accepted, and regenerating a stage
    /// marks every later stage as stale. Plain C#, so it works in the editor and at runtime.
    /// </summary>
    public sealed class TownGenerator
    {
        // A const, not a static field, so Unity 6.7's static-cleanup analyser stays quiet.
        private const int StageCount = StageIds.Count;

        private readonly TownGenerationState _state;
        private readonly IGenerationStage[] _stages = new IGenerationStage[StageCount];
        private readonly IHeightProvider _heights;

        public TownGenerator(TownGenerationState state, IEnumerable<IGenerationStage> stages, IHeightProvider heights = null)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _heights = heights ?? new FlatHeightProvider();

            if (stages == null)
            {
                throw new ArgumentNullException(nameof(stages));
            }

            foreach (var stage in stages)
            {
                int index = (int)stage.Id;
                if (_stages[index] != null)
                {
                    throw new ArgumentException($"More than one stage registered for {stage.Id}.", nameof(stages));
                }

                _stages[index] = stage;
            }
        }

        public TownGenerationState State => _state;

        /// <summary>
        /// Called before the generator changes the state, with a short description of the change.
        /// The editor uses it to record Undo.
        /// </summary>
        public event Action<string> BeforeChange;

        /// <summary>Called after a stage's output or status changed.</summary>
        public event Action<StageId> StageChanged;

        public bool HasStage(StageId id)
        {
            return _stages[(int)id] != null;
        }

        public StageStatus GetStatus(StageId id)
        {
            return _state.GetStage(id).status;
        }

        public uint GetSeed(StageId id)
        {
            return _state.GetStage(id).seed;
        }

        /// <summary>True if a stage is registered for <paramref name="id"/> and every earlier stage is accepted.</summary>
        public bool CanGenerate(StageId id)
        {
            if (!HasStage(id))
            {
                return false;
            }

            for (int i = 0; i < (int)id; i++)
            {
                if (_state.GetStage((StageId)i).status != StageStatus.Accepted)
                {
                    return false;
                }
            }

            return true;
        }

        public bool CanAccept(StageId id)
        {
            return CanGenerate(id) && GetStatus(id) == StageStatus.Generated;
        }

        /// <summary>
        /// True if regenerating <paramref name="id"/> would discard designer edits in a later stage.
        /// With <paramref name="includeStage"/>, the stage's own edits count too: pass it when the
        /// stage's seed or settings changed (a re-roll, or generating a stale stage), since its own
        /// edits may then no longer match anything.
        /// Ask the user before calling <see cref="Generate"/> or <see cref="Reroll"/> when this is true.
        /// </summary>
        public bool WouldDiscardDesignerEdits(StageId id, bool includeStage = false)
        {
            for (int i = includeStage ? (int)id : (int)id + 1; i < StageCount; i++)
            {
                var stage = _stages[i];
                if (stage != null && stage.HasDesignerEdits(_state))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Generates a stage with its current seed. Later stages become stale.</summary>
        public void Generate(StageId id)
        {
            RequireCanGenerate(id);
            BeforeChange?.Invoke($"Generate {id}");
            RunStage(id, notifyDownstream: true);
        }

        /// <summary>Picks the next seed for a stage and generates it. Later stages become stale.</summary>
        public void Reroll(StageId id)
        {
            RequireCanGenerate(id);
            BeforeChange?.Invoke($"Re-roll {id}");
            var record = _state.GetStage(id);
            record.seed = NextSeed(record.seed);
            RunStage(id, notifyDownstream: true);
        }

        /// <summary>Sets a stage's seed (for example one typed in by the designer) without generating.</summary>
        public void SetSeed(StageId id, uint seed)
        {
            BeforeChange?.Invoke($"Set {id} seed");
            _state.GetStage(id).seed = seed == 0 ? 1u : seed;
            StageChanged?.Invoke(id);
        }

        /// <summary>
        /// Marks a stage and every later non-empty stage as stale, for example after the designer
        /// changes the bounds or a stage's settings.
        /// </summary>
        public void MarkStale(StageId from)
        {
            bool anyToMark = false;
            for (int i = (int)from; i < StageCount; i++)
            {
                var status = _state.GetStage((StageId)i).status;
                if (status != StageStatus.Empty && status != StageStatus.Stale)
                {
                    anyToMark = true;
                    break;
                }
            }

            if (!anyToMark)
            {
                return;
            }

            BeforeChange?.Invoke($"Mark {from} stale");
            for (int i = (int)from; i < StageCount; i++)
            {
                var id = (StageId)i;
                var record = _state.GetStage(id);
                if (record.status == StageStatus.Empty || record.status == StageStatus.Stale)
                {
                    continue;
                }

                record.status = StageStatus.Stale;
                StageChanged?.Invoke(id);
            }
        }

        /// <summary>Approves a generated stage so the next stage can run.</summary>
        public void Accept(StageId id)
        {
            if (!CanAccept(id))
            {
                throw new InvalidOperationException($"{id} can only be accepted once it is generated and every earlier stage is accepted.");
            }

            BeforeChange?.Invoke($"Accept {id}");
            _state.GetStage(id).status = StageStatus.Accepted;
            StageChanged?.Invoke(id);
        }

        /// <summary>
        /// Returns an accepted stage to Generated so it can be changed again. Later stages keep
        /// their output but can't run until this stage is accepted again.
        /// </summary>
        public void Unaccept(StageId id)
        {
            var record = _state.GetStage(id);
            if (record.status != StageStatus.Accepted)
            {
                return;
            }

            BeforeChange?.Invoke($"Unaccept {id}");
            record.status = StageStatus.Generated;
            StageChanged?.Invoke(id);
        }

        /// <summary>Clears a stage and every later stage. Seeds are kept.</summary>
        public void Clear(StageId id)
        {
            BeforeChange?.Invoke($"Clear {id}");
            for (int i = StageCount - 1; i >= (int)id; i--)
            {
                var stageId = (StageId)i;
                _stages[i]?.Clear(_state);
                _state.GetStage(stageId).status = StageStatus.Empty;
                StageChanged?.Invoke(stageId);
            }
        }

        /// <summary>
        /// Rebuilds every non-empty stage, in order, from the saved seeds and designer edits,
        /// keeping each stage's status. Use it to recover a layout. Stops at the first stage
        /// with no registered implementation.
        /// </summary>
        public void Replay()
        {
            BeforeChange?.Invoke("Replay town");
            for (int i = 0; i < StageCount; i++)
            {
                var id = (StageId)i;
                var record = _state.GetStage(id);
                if (record.status == StageStatus.Empty || !HasStage(id))
                {
                    break;
                }

                var status = record.status;
                RunStage(id, notifyDownstream: false);
                record.status = status;
            }
        }

        /// <summary>Deterministic next seed, so re-roll sequences can be repeated.</summary>
        public static uint NextSeed(uint seed)
        {
            return SeedUtil.Derive(seed, int.MaxValue);
        }

        private void RunStage(StageId id, bool notifyDownstream)
        {
            var record = _state.GetStage(id);
            _stages[(int)id].Generate(new GenerationContext(_state, record.seed, _heights));
            record.status = StageStatus.Generated;
            StageChanged?.Invoke(id);

            if (!notifyDownstream)
            {
                return;
            }

            for (int i = (int)id + 1; i < StageCount; i++)
            {
                var laterId = (StageId)i;
                var laterRecord = _state.GetStage(laterId);
                if (laterRecord.status == StageStatus.Empty)
                {
                    continue;
                }

                _stages[i]?.OnUpstreamRegenerated(_state);
                laterRecord.status = StageStatus.Stale;
                StageChanged?.Invoke(laterId);
            }
        }

        private void RequireCanGenerate(StageId id)
        {
            if (!HasStage(id))
            {
                throw new InvalidOperationException($"No stage is registered for {id}.");
            }

            if (!CanGenerate(id))
            {
                throw new InvalidOperationException($"{id} can only run once every earlier stage is accepted.");
            }
        }
    }
}
