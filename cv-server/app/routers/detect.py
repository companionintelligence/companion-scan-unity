from typing import List

from fastapi import APIRouter

from app.routers.capture_errors import capture_errors
from app.schemas.detect import DetectRequest, DetectResponse
from app.pipelines.grounding_dino import run_grounding_dino

router = APIRouter()


@router.post("/detect", response_model=DetectResponse)
async def detect(request: DetectRequest) -> DetectResponse:
    with capture_errors():
        return run_grounding_dino(request)


@router.post("/detect/batch", response_model=List[DetectResponse])
async def detect_batch(requests: List[DetectRequest]) -> List[DetectResponse]:
    with capture_errors():
        return [run_grounding_dino(request) for request in requests]
