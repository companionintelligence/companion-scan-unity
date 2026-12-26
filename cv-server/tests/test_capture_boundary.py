"""Private capture data must not appear in validation and model errors."""

import base64
from io import BytesIO

from fastapi.testclient import TestClient
from PIL import Image
import pytest

from app.main import app
from app.model_manager import ModelManager
from app.utils.image_utils import decode_base64_image

client = TestClient(app)


def frame(fmt="JPEG"):
    data = BytesIO()
    Image.new("RGB", (16, 8)).save(data, format=fmt)
    return base64.b64encode(data.getvalue()).decode("ascii")


def test_valid_camera_jpeg_and_resize():
    assert decode_base64_image(frame(), max_side=4).size == (4, 2)
    assert decode_base64_image(frame(), max_side=1).size == (1, 1)


@pytest.mark.parametrize("encoded", [frame("PNG"), frame("TIFF"), "not a photo", frame() + "!"])
def test_camera_api_accepts_only_the_documented_encoding(encoded):
    with pytest.raises(ValueError):
        decode_base64_image(encoded)


@pytest.mark.parametrize("endpoint", ["detect", "detect/batch", "segment", "florence"])
def test_invalid_frame_rejected_before_loading_models(auth_headers, monkeypatch, endpoint):
    def unexpected():
        pytest.fail("Bad image reached a model")

    monkeypatch.setattr(ModelManager, "get_instance", unexpected)
    request = {"image": frame("PNG"), "prompt": "desk", "task": "<CAPTION>"}
    response = client.post("/v1/" + endpoint, headers=auth_headers,
                           json=[request] if endpoint.endswith("/batch") else request)
    assert response.status_code == 422
    assert request["image"] not in response.text


@pytest.mark.parametrize("prefix", ["", "/scan"])
def test_validation_error_does_not_echo_private_fields(auth_headers, prefix):
    message = {"image": frame(), "private": "fixture-room-identifier"}
    response = TestClient(app, root_path=prefix).post("/v1/detect", headers=auth_headers, json=message)
    assert response.status_code == 422
    assert message["image"] not in response.text
    assert message["private"] not in response.text


def test_model_failure_does_not_reveal_raw_exception(auth_headers, monkeypatch):
    def unavailable(_):
        raise RuntimeError("private fixture model path")

    monkeypatch.setattr("app.routers.detect.run_grounding_dino", unavailable)
    response = client.post("/v1/detect", headers=auth_headers, json={"image": frame(), "prompt": "desk"})
    assert response.status_code == 500
    assert "private fixture" not in response.text


def test_stream_recovers_after_invalid_frame_without_echo(auth_headers):
    with client.websocket_connect("/v1/stream", headers=auth_headers) as ws:
        for request in [{"image": frame("PNG"), "prompt": "desk"}, {"image": frame()}]:
            ws.send_json({"mode": "detect", "data": request})
            reply = ws.receive_json()
            assert "error" in reply and request["image"] not in str(reply)
        ws.send_json({"mode": "unknown"})
        assert ws.receive_json() == {"error": "Unsupported mode: unknown"}


def test_service_only_exposes_its_own_inference_api():
    # Serving the generic model-loading API is outside the CV server's contract.
    paths = {route.path for route in app.routes}
    assert {"/v1/detect", "/v1/segment", "/v1/florence"} <= paths
    assert paths.isdisjoint({"/load_model", "/v1/audio/transcriptions"})
