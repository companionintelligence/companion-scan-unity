import json

from fastapi import APIRouter, WebSocket, WebSocketDisconnect
from pydantic import ValidationError

from app.utils.image_utils import InvalidCapture
from app.pipelines.florence2 import run_florence2
from app.pipelines.grounded_sam2 import run_grounded_sam2
from app.pipelines.grounding_dino import run_grounding_dino
from app.schemas.detect import DetectRequest
from app.schemas.florence import FlorenceRequest
from app.schemas.segment import SegmentRequest

router = APIRouter()


@router.websocket("/stream")
async def stream(websocket: WebSocket) -> None:
    await websocket.accept()
    try:
        while True:
            payload = await websocket.receive_text()
            try:
                message = json.loads(payload)
                if not isinstance(message, dict) or not isinstance(message.get("data", {}), dict):
                    await websocket.send_json({"error": "Invalid capture request."})
                    continue
                mode = message.get("mode", "detect")
                data = message.get("data", {})
                if mode == "detect":
                    result = run_grounding_dino(DetectRequest(**data))
                elif mode == "segment":
                    result = run_grounded_sam2(SegmentRequest(**data))
                elif mode == "florence":
                    result = run_florence2(FlorenceRequest(**data))
                else:
                    await websocket.send_json({"error": "Unsupported mode: unknown"})
                    continue
            except (InvalidCapture, ValidationError, json.JSONDecodeError):
                await websocket.send_json({"error": "Invalid capture request."})
                continue
            except Exception:
                await websocket.send_json({"error": "Image processing failed."})
                continue

            await websocket.send_text(result.model_dump_json())
    except WebSocketDisconnect:
        return
