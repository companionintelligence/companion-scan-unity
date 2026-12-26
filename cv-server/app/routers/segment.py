from fastapi import APIRouter

from app.routers.capture_errors import capture_errors
from app.schemas.segment import SegmentRequest, SegmentResponse
from app.pipelines.grounded_sam2 import run_grounded_sam2

router = APIRouter()


@router.post("/segment", response_model=SegmentResponse)
async def segment(request: SegmentRequest) -> SegmentResponse:
    with capture_errors():
        return run_grounded_sam2(request)
