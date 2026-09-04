using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using System;
using System.Collections.Generic;

namespace ItemValuation;

/// <summary>
/// Reduces standalone simulated-player offers to one minimum per template. No trader, human
/// listing, composite offer or generated base-price fallback is allowed into this table.
/// </summary>
internal static class FleaMinimums
{
    internal static Dictionary<string, double> Build(IEnumerable<RagfairOffer> offers)
    {
        var result = new Dictionary<string, double>();
        foreach (var offer in offers)
        {
            if (offer == null || !offer.IsFakePlayerOffer()) continue;
            // Composite listing prices already contain attachments; summing them again on the
            // client would count those attachments twice.
            if (offer.Items == null || offer.Items.Count != 1) continue;
            var price = offer.RequirementsCost;
            if (!price.HasValue || price <= 0 || !double.IsFinite(price.Value)) continue;
            var template = offer.Items[0].Template.ToString();
            if (!result.TryGetValue(template, out var current) || price < current)
                result[template] = price.Value;
        }
        return result;
    }
}
