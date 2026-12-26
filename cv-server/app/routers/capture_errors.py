"""Keep model paths, prompts and frame data out of public errors."""
from contextlib import contextmanager
from typing import Iterator

from fastapi import HTTPException

from app.utils.image_utils import InvalidCapture


@contextmanager
def capture_errors() -> Iterator[None]:
    try:
        yield
    except InvalidCapture as exc:
        raise HTTPException(status_code=422, detail="Invalid JPEG frame.") from exc
    except Exception as exc:
        raise HTTPException(status_code=500, detail="Image processing failed.") from exc
