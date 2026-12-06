namespace R4N.Launcher.Core.Util;

/// <summary>Brings a bound list in line with a new ordered source WITHOUT clearing it: rows whose key survives
/// keep their object (so a list's selection, focus and scroll stay on them), changed rows are updated in place,
/// missing rows are removed and new rows inserted at their position. Clearing a two-way-bound list is what made
/// 1.0.1 push a null selection into the prompt editor on every save and search.</summary>
public static class ListReconciler
{
    public static void Reconcile<TItem, TSource, TKey>(IList<TItem> target, IReadOnlyList<TSource> source,
        Func<TItem, TKey> itemKey, Func<TSource, TKey> sourceKey, Func<TSource, TItem> create, Action<TItem, TSource> update)
        where TKey : notnull
    {
        var wanted = new HashSet<TKey>(source.Select(sourceKey));
        for (var i = target.Count - 1; i >= 0; i--)
            if (!wanted.Contains(itemKey(target[i]))) target.RemoveAt(i);

        var byKey = target.ToDictionary(itemKey);
        for (var i = 0; i < source.Count; i++)
        {
            var k = sourceKey(source[i]);
            if (byKey.TryGetValue(k, out var item))
            {
                update(item, source[i]);
                var at = target.IndexOf(item);
                if (at != i)
                {
                    // ObservableCollection.Move keeps the object in the list, so a bound selection never drops
                    if (target is System.Collections.ObjectModel.ObservableCollection<TItem> oc) oc.Move(at, i);
                    else { target.RemoveAt(at); target.Insert(i, item); }
                }
            }
            else
            {
                var n = create(source[i]);
                target.Insert(i, n);
                byKey[k] = n;
            }
        }
    }
}
