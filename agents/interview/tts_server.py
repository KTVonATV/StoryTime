"""Minimal OpenAI-compatible TTS HTTP server backed by edge-tts (open source)."""
from __future__ import annotations

import io
import os

import edge_tts
import uvicorn
from fastapi import FastAPI, Response
from pydantic import BaseModel, Field

app = FastAPI(title="StoryTime Edge TTS")
DEFAULT_VOICE = os.getenv("ARIA_TTS_VOICE", "en-US-JennyNeural")


class SpeechRequest(BaseModel):
    model: str = "edge-tts"
    input: str = Field(..., min_length=1)
    voice: str | None = None


@app.get("/health")
async def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/v1/audio/speech")
async def speech(body: SpeechRequest) -> Response:
    voice = body.voice or DEFAULT_VOICE
    # Map OpenAI-ish names to Edge neural voices.
    aliases = {
        "nova": "en-US-JennyNeural",
        "alloy": "en-US-AriaNeural",
        "shimmer": "en-US-JennyNeural",
        "warm": "en-US-JennyNeural",
        "aria": "en-US-AriaNeural",
    }
    voice = aliases.get(voice.lower(), voice)
    communicate = edge_tts.Communicate(body.input, voice)
    buf = io.BytesIO()
    async for chunk in communicate.stream():
        if chunk["type"] == "audio":
            buf.write(chunk["data"])
    return Response(content=buf.getvalue(), media_type="audio/mpeg")


if __name__ == "__main__":
    uvicorn.run(app, host="0.0.0.0", port=int(os.getenv("PORT", "5500")))
