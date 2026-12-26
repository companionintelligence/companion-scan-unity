import base64
from io import BytesIO

from PIL import Image


class InvalidCapture(ValueError):
    """A camera frame that cannot be processed as a JPEG."""


def decode_base64_image(image_b64: str, max_side: int | None = None) -> Image.Image:
    try:
        image_bytes = base64.b64decode(image_b64, validate=True)
        # The headset and web clients send JPEG. Do not invoke unrelated format loaders.
        with Image.open(BytesIO(image_bytes), formats=("JPEG",)) as source:
            if Image.MAX_IMAGE_PIXELS and source.width * source.height > Image.MAX_IMAGE_PIXELS:
                raise InvalidCapture("Frame too large")
            image = source.convert("RGB")
    except (ValueError, OSError, SyntaxError, Image.DecompressionBombError) as exc:
        raise InvalidCapture("Expected a base64 JPEG camera frame.") from exc

    if max_side is None or max_side <= 0:
        return image

    width, height = image.size
    longest_side = max(width, height)
    if longest_side <= max_side:
        return image

    scale = max_side / float(longest_side)
    new_size = (max(1, int(width * scale)), max(1, int(height * scale)))
    return image.resize(new_size, resample=Image.BILINEAR)
