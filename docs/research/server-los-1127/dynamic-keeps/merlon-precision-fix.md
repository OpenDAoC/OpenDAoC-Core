# Fractional player position: confirmed merlon false block

The original overhead screenshot reported source `(652442,344451,5268)` and
target `(652246,344437,4696)`. Its rounded ray intersects a merlon, but no native
reply was captured at that original position. The subsequent live comparison
was at `(652335.4375,344558.71875,5284.366699)` and is the confirmed regression.

The client replied clear while the server replied blocked (completed in 94ms).
Passive native capture confirms player model10, Tall80, eye64 and no floating
offset. The target is model603/size55 with native floating offset50. The native
positions are retained in `topdown-native-endpoints-21496.json`.

The server already retained exactly those fractional source coordinates in
`PlayerMovementComponent._ownerPosition`, received through the existing movement
pipeline. LoS instead used integer `GameObject.X/Y/Z`, truncating the source to
`(652335,344558,5284)`. That moves the ray into two legitimate intact merlon
triangles. Keeping the fractional source clears the same triangles for both the
client's float offset50 and the server's canonical55. Changing only the float
offset while retaining the integer source still blocks: this isolates rounding
as the cause of this measured mismatch.

`MovementComponent.TryGetPrecisePosition` returns a copy of the existing cached
position only when it is finite, int-representable, and truncates to the owner's
current logical coordinates. Direct moves and stale caches fall back until the
existing `ForceUpdatePosition` resets the cache. Player LoS eyes now use this
position. No collision triangles were removed, geometry tolerance widened or
client LoS flags trusted. The new accessor allocates nothing and does no I/O.

The final server restarted successfully in 131.937 seconds. The live fixture
reports rounded-ray false, precise-ray true, solid-wall false. The window fixture
also remains true. All 128 focused LoS tests and 109 time-trial tests pass.
Fresh client comparison after this restart is available through the seed; the
completed client reply before the fix was clear. See
`merlon-precision-live-validation.json`.

Kiki seed `los-benowyc-merlon-regression` starts a Briton Sorcerer near the
captured graze, at the nearest clear integer point `(652335,344559,5284)`, with
the fixed fairy target. Its automatic checks use the retained exact fractional
ray and rounded control. **Compare with client** checks the actual current
player position after the scene loads; stand still during the request. It does
not move an already online character or change keep state.
