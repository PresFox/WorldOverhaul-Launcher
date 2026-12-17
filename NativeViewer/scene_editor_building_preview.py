"""Load optional installed building chooser images without disturbing selection."""

from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageOps


_IMAGE_NAMES = ("imgpreview", "imagegui", "preview")
_IMAGE_EXTENSIONS = (".png", ".jpg", ".jpeg", ".dds", ".tga", ".bmp")


def building_preview_path(game: Path, asset) -> Path | None:
    """Find a building's packaged image preview beside its renderconfig.ini."""
    config = Path(asset.value)
    if not config.is_absolute():
        config = Path(game) / config
    directory = config.parent
    for stem in _IMAGE_NAMES:
        for extension in _IMAGE_EXTENSIONS:
            path = directory / f"{stem}{extension}"
            if path.is_file():
                return path
    return None


def load_building_preview(game: Path, asset, size=(320, 220)):
    """Return a fitted RGB preview, or None when absent or unreadable."""
    path = building_preview_path(game, asset)
    if path is None:
        return None
    try:
        with Image.open(path) as source:
            if source.width * source.height > 16_777_216:
                return None
            source.thumbnail(size, Image.Resampling.LANCZOS)
            image = ImageOps.exif_transpose(source).convert("RGBA")
        background = Image.new("RGBA", image.size, (255, 255, 255, 255))
        background.alpha_composite(image)
        fitted = ImageOps.contain(background.convert("RGB"), size, Image.Resampling.LANCZOS)
        canvas = Image.new("RGB", size, (255, 255, 255))
        canvas.paste(fitted, ((size[0] - fitted.width) // 2, (size[1] - fitted.height) // 2))
        return canvas
    except (OSError, ValueError, SyntaxError, Image.DecompressionBombError, NotImplementedError):
        return None
