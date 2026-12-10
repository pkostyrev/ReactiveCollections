using System;

namespace ReactiveCollections
{
     /// <summary>
    /// Объединение двух источников одного типа по семантике Concat.
    /// </summary>
    /// <typeparam name="T">Тип элемента обоих источников.</typeparam>
    /// <remarks>
    public sealed class MergeNode<T> : ObservableNode<T>
    {
        private const int SourceFirst = 0;
        private const int SourceSecond = 1;

        private readonly IObservableList<T> _first;
        private readonly IObservableList<T> _second;

        /// <summary>
        /// Количество элементов первого источника в merged-списке. Ведётся
        /// по событиям, а не через <c>_first.Count</c>: внутри батча источник
        /// уже в финальном состоянии.
        /// </summary>
        private int _firstCount;

        public MergeNode(IObservableList<T> first, IObservableList<T> second)
        {
            _first = first ?? throw new ArgumentNullException(nameof(first));
            _second = second ?? throw new ArgumentNullException(nameof(second));

            Initialize();

            _first.Changed += OnFirstChanged;
            _second.Changed += OnSecondChanged;
        }

        private void Initialize()
        {
            foreach (var item in _first)
                AddInternal(item);

            _firstCount = Items.Count;

            foreach (var item in _second)
                AddInternal(item);
        }

        protected override void DisposeCore()
        {
            _first.Changed -= OnFirstChanged;
            _second.Changed -= OnSecondChanged;
            base.DisposeCore();
        }

        private void OnFirstChanged(Change<T> change) => ApplyChange(change, SourceFirst);
        private void OnSecondChanged(Change<T> change) => ApplyChange(change, SourceSecond);

        private void ApplyChange(Change<T> change, int sourceId)
        {
            switch (change)
            {
                case BatchChange<T> batch:
                    foreach (var inner in batch.Changes)
                        ApplyChange(inner, sourceId);
                    break;

                case AddChange<T> add:
                    if (AddAtInternal(OffsetFor(sourceId) + add.Index, add.Item)
                        && sourceId == SourceFirst)
                        _firstCount++;
                    break;

                case RemoveChange<T> remove:
                    if (RemoveAtInternal(OffsetFor(sourceId) + remove.Index)
                        && sourceId == SourceFirst)
                        _firstCount--;
                    break;

                case UpdateChange<T> update:
                    UpdateAtInternal(OffsetFor(sourceId) + update.Index);
                    break;

                case ReplaceChange<T> replace:
                    ReplaceAtInternal(OffsetFor(sourceId) + replace.Index, replace.NewItem);
                    break;

                case MoveChange<T> move:
                    MoveInternal(
                        OffsetFor(sourceId) + move.FromIndex,
                        OffsetFor(sourceId) + move.ToIndex);
                    break;

                case ResetChange<T>:
                    OnReset(sourceId);
                    break;

                default:
                    throw new NotSupportedException(
                        $"Unsupported change: {change.GetType().Name}");
            }
        }

        /// <summary>
        /// Смещение элементов источника в merged-списке: 0 для первого,
        /// количество элементов первого — для второго.
        /// </summary>
        private int OffsetFor(int sourceId)
            => sourceId == SourceFirst ? 0 : _firstCount;

        /// <summary>
        /// Удаляет блок сброшенного источника, не перечитывая источники:
        /// внутри батча они уже в финальном состоянии, а последующие
        /// изменения батча применяются следом.
        /// </summary>
        /// <remarks>
        /// Если после удаления merged-список пуст — публикуется один
        /// <see cref="ResetChange{T}"/>. Иначе блок удаляется серией
        /// <see cref="RemoveChange{T}"/> в одном <see cref="BatchChange{T}"/>:
        /// <c>ResetChange</c> означает «список очищен», и подписчики
        /// потеряли бы элементы другого источника.
        /// </remarks>
        private void OnReset(int sourceId)
        {
            ThrowIfDisposed();

            int start = OffsetFor(sourceId);
            int count = sourceId == SourceFirst ? _firstCount : Items.Count - _firstCount;

            if (count == 0)
                return;

            if (sourceId == SourceFirst)
                _firstCount = 0;

            if (count == Items.Count)
            {
                Items.Clear();
                Raise(new ResetChange<T>());
                return;
            }

            BeginBatchMode();
            try
            {
                for (int i = 0; i < count; i++)
                    RemoveAtInternal(start);
            }
            finally
            {
                EndBatchMode();
            }
        }
    }
}