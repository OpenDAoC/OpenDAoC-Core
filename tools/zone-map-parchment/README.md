# Blackthorn Zone Map Parchment

Converts raw zone renders from [Merec/DAoC-MapCreator](https://github.com/Merec/DAoC-MapCreator) into old parchment-style base zone images.

This tool deliberately does **not** add markers, labels, keeps, POIs, realm ownership, or live overlays. It only styles the base image.

## Workflow

1. Generate raw zone images in DAoC-MapCreator.
   - Prefer `PNG`.
   - Use `2048` or `4096` output while tuning.
   - Enable the base layers you want baked into the image: terrain background, lightmap, water, bounds, fixtures, trees.
   - Leave marker/annotation work out of this step.

2. Run the parchment pass:

   ```powershell
   dotnet run --project tools/zone-map-parchment -- `
     --input D:\daoc-maps\raw `
     --output D:\daoc-maps\parchment `
     --recursive `
     --overwrite
   ```

3. The output images keep the same dimensions as the input images and are written with `_parchment` added to the filename.

## Presets

```powershell
--preset classic
```

Balanced parchment, muted greens, blue-gray water, and sepia inked terrain edges. This is the default.

```powershell
--preset faded
```

Brighter, lower-contrast parchment for gameplay readability.

```powershell
--preset ink
```

Darker war-room style with heavier ink lines and stronger edge aging.

Use `--strength` to push the style softer or harder:

```powershell
--strength 0.75
--strength 1.25
```

## Options

```text
--input <file-or-directory>     Raw DAoC-MapCreator image or folder.
--output <directory>            Destination for styled maps.
--preset <classic|faded|ink>    Default: classic.
--strength <0.0-1.5>            Default: 1.0.
--suffix <text>                 Default: _parchment.
--format <png|jpg>              Default: png.
--quality <1-100>               JPEG only. Default: 95.
--recursive                     Include nested input directories.
--flat                          Do not preserve nested directory layout.
--overwrite                     Replace existing output files.
```

## Notes

The renderer uses deterministic procedural paper grain, fiber noise, water detection, shoreline darkening, terrain edge inking, and aged-edge shading. Because it is a post-process, the MapCreator export remains the source of geographic truth.
