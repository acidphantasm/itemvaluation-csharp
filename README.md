# Item Valuation

Server-side item classification and a bundled, read-only client valuation UI for SPT 4.1.3.
Both components belong to Item Valuation. No external pricing or selling mod is required.
The client does not sell items, change inventory, or register sale hotkeys.

## Installation

Install both components with the game and server stopped:

- Server: `SPT_Runtime/user/mods/acidphantasm-itemvaluation/acidphantasm-itemvaluation.dll`.
  Keep the mod's existing configuration and other server files.
- Client: `BepInEx/plugins/ItemValuation/ItemValuation.Client.dll`.

The client depends only on SPT's included client libraries, BepInEx and the game assemblies.
SPT 4.1.0 client compatibility is not claimed: the item-card hook targets the 4.1.3 API.
Game assemblies and authentication credentials are never bundled.

## Price display

The hover tooltip and opened item card display one recommendation: the best trader payout,
or the minimum simulated-player flea listing value minus EFT's listing fee, whichever is higher.
A tie selects the trader. Multi-cell items also display the winning value per occupied slot;
one-cell items do not repeat the same amount. Added labels are in English.

Valuation follows the actual item tree, including weapon attachments, magazines and ammunition
quantities. Trader quotes include the tree once. Flea valuation sums each component's minimum
and uses EFT's condition/resource adjustment. Cached trader quotes follow item IDs, templates,
stacks, FIR state, condition and footprint, so changing an assembly does not require a restart.

Outside raids, flea eligibility uses EFT's item-selection rules, market availability, offer capacity
and RUB available to pay the fee. During raids, the display estimates a sale after successful
extraction: template/attachment restrictions, container contents and the configured FIR rule
still apply, but stash cash, listing capacity and the item's current raid address do not.
FIR retention after extraction is not guaranteed.

## Sources and limitations

- The live-price endpoint accepts only `IsFakePlayerOffer()` listings.
- Trader, human-player and unclassified offers do not participate.
- Composite offers are excluded to prevent counting their attachments twice.
- There is no generated-price, handbook-price or general market-query fallback in the client
  flea recommendation. If any component lacks a qualifying standalone offer, no complete flea
  quote is available and only the trader quote can be displayed.
- The client loads a session snapshot; it does not query the server while in a raid.
  The server caches its snapshot for ten minutes. This is not continuous live-price polling.
- Server background colours remain template/default-preset estimates, separate from instance
  prices. Their existing hourly Live Flea Prices refresh now recalculates assemblies even when
  only a component price changes.
- Prices may initially be unavailable while the snapshot or trader assortments load.

## Building

Use .NET SDK 10 and an existing SPT 4.1.3 installation:

```powershell
dotnet build ItemValuation.sln -c Release -p:SptPath="C:\SPT" -p:DeployOnBuild=false
dotnet run --project Tests/ItemValuation.Tests.csproj -c Release
```

`DeployOnBuild=false` skips the original server deployment/archive target. The new client project
never deploys automatically. Copy only the produced mod DLLs when intentionally installing.

## Validation

The server and client compile against SPT 4.1.3. Reducer regression tests cover simulated-player
selection, exclusions, invalid prices and the absence of fallback values. Existing server-side
nullable warnings remain. This standalone extraction has not been visually tested in the game.

Manual checks before release:

- Compare a 1x1 item with a larger item in both tooltip and card.
- Compare FIR and non-FIR items with the flea enabled and disabled.
- Change a scope, magazine, ammo quantity, item condition and folding stock; reopen the card.
- Check trader/flea ties, commission affordability and occupied offer slots.
- Verify raid estimates retain flea pricing for eligible loot without network requests.
- Verify that a cheap trader listing cannot lower the simulated-player minimum.
