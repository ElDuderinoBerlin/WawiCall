using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WawiCallPro.Interfaces.Directory;

namespace WawiCallPro.Plugin.Windows;

internal sealed record PartyTopArticle(string? ArticleNumber, string? Description, string Unit, decimal Quantity,
    ImmutableArray<PartyArticleOrder> Orders);

internal sealed record PartyArticleOrder(string Number, DateOnly EntryDate, decimal Quantity);

internal static class PartyTopArticles
{
    private static readonly ConditionalWeakTable<PartyOrder[], Ranking> Rankings = new();

    internal static ImmutableArray<PartyTopArticle> RankForSnapshot(ImmutableArray<PartyOrder> orders, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (orders.IsDefaultOrEmpty) return [];
        // A refresh supplies a new order snapshot. The old ranking can be collected with its orders.
        return Rankings.GetValue(ImmutableCollectionsMarshal.AsArray(orders)!,
            _ => new Ranking(Rank(orders, token))).Articles;
    }

    internal static ImmutableArray<PartyTopArticle> Rank(ImmutableArray<PartyOrder> orders, CancellationToken token)
    {
        var lines = from order in orders
                    from position in order.Positions
                    where position.CountsAsOrderedArticle && position.Quantity is not null && !string.IsNullOrWhiteSpace(position.Unit)
                        && (position.ArticleId is > 0 || !string.IsNullOrWhiteSpace(position.ArticleNumber))
                    select (Order: order, Position: position);

        return lines.GroupBy(line =>
            {
                var position = line.Position;
                var articleId = position.ArticleId is > 0 ? position.ArticleId : null;
                return (Id: articleId, Number: articleId is null ? position.ArticleNumber!.Trim() : null, Unit: position.Unit!.Trim());
            })
            .Select(article =>
            {
                token.ThrowIfCancellationRequested();
                var matchingOrders = article.GroupBy(line => line.Order.Id)
                    .OrderByDescending(group => group.First().Order.EntryDate).ThenBy(group => group.Key)
                    .Select(group => new PartyArticleOrder(group.First().Order.Number, group.First().Order.EntryDate,
                        group.Sum(line => line.Position.Quantity!.Value))).ToImmutableArray();
                var number = article.Select(line => line.Position.ArticleNumber).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                var description = article.Select(line => line.Position.Description).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                return new PartyTopArticle(number ?? article.Key.Number, description, article.Key.Unit,
                    matchingOrders.Sum(order => order.Quantity), matchingOrders);
            })
            .OrderBy(article => article.Unit, StringComparer.Ordinal)
            .ThenByDescending(article => article.Quantity)
            .ThenBy(article => article.ArticleNumber, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private sealed record Ranking(ImmutableArray<PartyTopArticle> Articles);
}
