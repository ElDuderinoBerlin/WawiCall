using Quantarix.Lexware.APIService.Models;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Parties;
using Inputs = Quantarix.Lexware.APIService.Models.Inputs;

namespace WawiCallPro.Plugins.Lexware.Pro;

public sealed partial class ProBusinessDirectory
{
    internal async Task<(Tag[] Catalog, HashSet<int> Assigned)> ReadRecordTagsAsync(PartyKey owner, CancellationToken token)
    {
        var assigned = await ReadAssignedTagsAsync(owner, token).ConfigureAwait(false);
        var catalog = await session.ReadCompanyAsync(owner.Company,
            (client, apiToken, ct) => client.GetTagsAsync(apiToken, cancellationToken: ct), token).ConfigureAwait(false);
        if (catalog.Any(tag => tag.Id <= 0) || catalog.Select(tag => tag.Id).Distinct().Count() != catalog.Count
            || !assigned.IsSubsetOf(catalog.Select(tag => tag.Id)))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        return (catalog.OrderBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(tag => tag.Id).ToArray(), assigned);
    }

    internal async Task SaveRecordTagsAsync(PartyKey owner, HashSet<int> baseline, HashSet<int> desired, CancellationToken token)
    {
        var (catalog, current) = await ReadRecordTagsAsync(owner, token).ConfigureAwait(false);
        if (!baseline.SetEquals(current) || !desired.IsSubsetOf(catalog.Select(tag => tag.Id)))
            throw new PartyMasterDataConflictException();
        await ChangeRecordTagsAsync(owner, desired.Except(current).ToList(), add: true, token).ConfigureAwait(false);
        await ChangeRecordTagsAsync(owner, current.Except(desired).ToList(), add: false, token).ConfigureAwait(false);
        var saved = await ReadAssignedTagsAsync(owner, token).ConfigureAwait(false);
        if (!saved.SetEquals(desired)) throw new ProAdapterException(ProFailure.InvalidResponse);
    }

    internal async Task<List<TagColor>> ReadRecordTagColorsAsync(PartyKey owner, CancellationToken token)
    {
        try
        {
            return await session.ReadCompanyAsync(owner.Company,
                (client, apiToken, ct) => client.GetTagColorsAsync(apiToken, cancellationToken: ct), token).ConfigureAwait(false);
        }
        catch (ProAdapterException error) when (error.Failure == ProFailure.InvalidResponse)
        {
            return [];
        }
    }

    internal async Task<Tag> CreateRecordTagAsync(PartyKey owner, string name, int colorId, CancellationToken token)
    {
        var (catalog, _) = await ReadRecordTagsAsync(owner, token).ConfigureAwait(false);
        var matching = catalog.Where(tag => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matching.Length == 1)
        {
            if (colorId != 0 && matching[0].TagColor?.Id != colorId)
                throw new PartyMasterDataValidationException("Ein Tag mit diesem Namen hat bereits eine andere Farbe.");
            return matching[0];
        }
        if (matching.Length > 1)
            throw new PartyMasterDataValidationException("Dieser Tag-Name ist im Mandanten mehrfach vorhanden. Bitte einen vorhandenen Tag auswählen.");

        var result = await session.WriteCompanyAsync(owner.Company,
            (client, apiToken, ct) => client.CreateTagAsync(apiToken,
                new Inputs.CreateTagInput { Data = new() { Name = name, TagColorId = colorId == 0 ? null : colorId } }, ct),
            token).ConfigureAwait(false);
        if (result is not { IsSuccess: true, Value.Id: > 0 } || !string.Equals(result.Value.Name, name, StringComparison.Ordinal))
            throw new ProAdapterException(ProFailure.InvalidResponse);
        var (updated, _) = await ReadRecordTagsAsync(owner, token).ConfigureAwait(false);
        return updated.SingleOrDefault(tag => tag.Id == result.Value.Id && string.Equals(tag.Name, name, StringComparison.Ordinal)
                && (colorId == 0 || tag.TagColor?.Id == colorId))
            ?? throw new ProAdapterException(ProFailure.InvalidResponse);
    }

    private async Task<HashSet<int>> ReadAssignedTagsAsync(PartyKey owner, CancellationToken token)
    {
        var record = await ReadRecordSectionAsync(owner, "tags { id }", token).ConfigureAwait(false);
        var tags = record.GetProperty("tags");
        return tags.EnumerateArray().Select(tag => tag.GetProperty("id").GetInt32()).ToHashSet();
    }

    private async Task ChangeRecordTagsAsync(PartyKey owner, List<int> tags, bool add, CancellationToken token)
    {
        if (tags.Count == 0) return;
        var id = RecordId(owner);
        if (owner.Kind == PartyKind.Customer)
        {
            var result = await session.WriteCompanyAsync(owner.Company, (client, apiToken, ct) => add
                ? client.AddTagsToCustomerAsync(apiToken, new Inputs.AddTagsToCustomerInput { CustomerId = id, TagIds = tags }, ct)
                : client.RemoveTagsFromCustomerAsync(apiToken, new Inputs.RemoveTagsFromCustomerInput { CustomerId = id, TagIds = tags }, ct), token)
                .ConfigureAwait(false);
            if (!result.IsSuccess || result.Value?.Id != id) throw new ProAdapterException(ProFailure.InvalidResponse);
        }
        else
        {
            var result = await session.WriteCompanyAsync(owner.Company, (client, apiToken, ct) => add
                ? client.AddTagsToSupplierAsync(apiToken, new Inputs.AddTagsToSupplierInput { SupplierId = id, TagIds = tags }, ct)
                : client.RemoveTagsFromSupplierAsync(apiToken, new Inputs.RemoveTagsFromSupplierInput { SupplierId = id, TagIds = tags }, ct), token)
                .ConfigureAwait(false);
            if (!result.IsSuccess || result.Value?.Id != id) throw new ProAdapterException(ProFailure.InvalidResponse);
        }
    }
}
