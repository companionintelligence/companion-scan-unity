from fastapi import APIRouter

from app.routers.capture_errors import capture_errors
from app.schemas.florence import FlorenceRequest, FlorenceResponse
from app.pipelines.florence2 import run_florence2

router = APIRouter()


@router.post("/florence", response_model=FlorenceResponse)
async def florence(request: FlorenceRequest) -> FlorenceResponse:
    with capture_errors():
        return run_florence2(request)
