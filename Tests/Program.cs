using ItemValuation;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

// Exercise SPT's real offer models and classification, rather than a duplicated test enum.
var creators = Enum.GetValues<OfferCreator>();
var simulated = creators.Single(c => new RagfairOffer { CreatedBy = c, User = null }.IsFakePlayerOffer());
const string template = "5448be9a4bdc2dfd2f8b456a";
RagfairOffer Offer(OfferCreator? creator, double price, int parts = 1) => new()
{
    CreatedBy = creator,
    // The reducer only needs CreatedBy, items and price; it never reads seller profile data.
    User = null,
    RequirementsCost = price,
    Items = Enumerable.Range(0, parts).Select(_ => new Item { Id = template, Template = template }).ToList()
};
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
}

var offers = creators.Where(c => c != simulated).Select(c => Offer(c, 1)).ToList();
offers.AddRange([Offer(null, 1), Offer(simulated, 120), Offer(simulated, 100)]);
Check(FleaMinimums.Build(offers)[template] == 100,
    "Trader, human and unclassified offers cannot undercut simulated-player minimums");
offers.AddRange([Offer(simulated, 1, 2), Offer(simulated, 0), Offer(simulated, -1),
    Offer(simulated, double.NaN), Offer(simulated, double.PositiveInfinity)]);
Check(FleaMinimums.Build(offers)[template] == 100,
    "Composite and invalid-priced offers are excluded");
Check(FleaMinimums.Build([Offer(simulated, 55)])[template] == 55,
    "The minimum is taken from the existing simulated-player listing");
Check(FleaMinimums.Build(creators.Where(c => c != simulated).Select(c => Offer(c, 1))).Count == 0,
    "No simulated-player offer means no fallback price");
Check(FleaMinimums.Build(Array.Empty<RagfairOffer>()).Count == 0,
    "An empty market yields an empty snapshot");
