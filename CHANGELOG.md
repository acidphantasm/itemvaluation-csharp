# Changes

## 2.1.2 contribution

- Recalculate default-preset classifications on the existing Live Flea Prices refresh even when
  the root price is unchanged.
- Sum default-preset components, including nested stacks and ammunition, and use the assembled
  footprint for per-slot classification.
- Honour the configured trader/flea source for background-price thresholds.
- Add a standalone Item Valuation client component for instance-aware hover and item-card prices.
- Replace static template-description prices with actual item-tree recommendations.
- Include total and per-slot values, omitting the redundant per-slot value for one-cell items.
- Compare the best trader payout against the minimum flea value after EFT's fee; prefer the
  trader on a tie.
- Respect item state, condition, FIR rules and installed components; invalidate cached trader
  quotes when the relevant item-tree state or footprint changes.
- Retain snapshot-based flea estimates during raids, using post-extraction eligibility.
- Build flea minimums exclusively from standalone simulated-player offers using SPT's
  `IsFakePlayerOffer()`; exclude traders, human players, composites and fallback prices.
- Keep original ammo-name annotations and server colour configuration.
- Document the added code and labels in English.
- Add build separation, installation instructions and five market-reducer regression checks.
