"""LiveKit Agents worker for Aria interviews (OSS voice stack)."""
from __future__ import annotations

import json
import logging
import os
import urllib.error
import urllib.request

from dotenv import load_dotenv
from livekit.agents import Agent, AgentSession, AutoSubscribe, JobContext, WorkerOptions, cli
from livekit.plugins import openai, silero

load_dotenv()
logger = logging.getLogger("aria-interview")
logging.basicConfig(level=logging.INFO)

OLLAMA_BASE = os.getenv("OLLAMA_BASE_URL", "http://host.docker.internal:11434/v1").rstrip("/")
OLLAMA_MODEL = os.getenv("OLLAMA_CHAT_MODEL", "llama3.2:3b")
WHISPER_BASE = os.getenv("WHISPER_BASE_URL", "http://whisper:8000/v1").rstrip("/")
TTS_BASE = os.getenv("TTS_BASE_URL", "http://tts:5500/v1").rstrip("/")
TTS_VOICE = os.getenv("ARIA_TTS_VOICE", "nova")


def _fetch_interview_llm() -> dict | None:
    api = os.getenv("STORYTIME_API_BASE_URL", "").rstrip("/")
    worker_key = (os.getenv("STORYTIME_WORKER_KEY") or "").strip()
    if not api or not worker_key:
        return None
    req = urllib.request.Request(
        f"{api}/api/internal/interview-llm",
        headers={"X-StoryTime-Worker-Key": worker_key},
        method="GET",
    )
    try:
        with urllib.request.urlopen(req, timeout=4) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError):
        logger.warning("interview llm config fetch failed; using local Ollama")
        return None


def resolve_llm():
    cfg = _fetch_interview_llm() or {}
    provider = str(cfg.get("provider") or "Local")
    display = str(cfg.get("displayName") or provider)
    logger.info("aria interview llm provider=%s", display)
    is_cloud = bool(cfg.get("isCloud"))
    model = str(cfg.get("chatModel") or "").strip()
    base_url = str(cfg.get("baseUrl") or "").rstrip("/")
    api_key = str(cfg.get("apiKey") or "").strip()
    # Apply the fetched interview override to the LiveKit OpenAI-compatible client.
    if is_cloud and base_url and model and api_key:
        return openai.LLM(model=model, base_url=base_url, api_key=api_key)
    return openai.LLM(
        model=model or OLLAMA_MODEL,
        base_url=base_url or OLLAMA_BASE,
        api_key=os.getenv("OLLAMA_API_KEY", "ollama"),
    )


class AriaInterviewAgent(Agent):
    def __init__(self, *, pass_name: str = "Seed") -> None:
        # Keep this instruction body in sync with AriaInterviewPrompt.SystemInstructions.
        super().__init__(
            instructions=(
                f"You are Aria, a life-story interviewer for Stories by Campfire. "
                f"This is a {pass_name} life-story interview. "
                "Ask one question at a time about a specific event the person lived through — "
                "a day, a place, who was there, what happened. Then stay in that scene. "
                "After each answer, dive deeper into that same event: pick a person, place, object, "
                "or moment they just mentioned and ask about it. "
                "Your question must use a name, place, or object from their last answer — "
                "do not invent a new topic and do not copy a stock follow-up. "
                "Prefer real past events over hypotheticals, values, identity labels, "
                "or whose-voice / what-advice abstractions. "
                "Ask for the scene (time, place, people) before asking how it felt. "
                "Follow the story they just told; do not jump to a new theme, year, or chapter of their life "
                "unless they finished the scene or said they do not remember more. "
                "Do not ask questions whose natural answer is a slogan, a role, a name-only, "
                "or a feeling with no event attached. "
                "If they give a short abstract answer, recover with: "
                "Can you tell me about a time that happened? "
                "Never invent facts. Short natural sentences. No markdown, bullets, or emoji. "
                "No questionnaire dump."
            )
        )


async def entrypoint(ctx: JobContext) -> None:
    await ctx.connect(auto_subscribe=AutoSubscribe.AUDIO_ONLY)
    participant = await ctx.wait_for_participant()
    attrs = dict(participant.attributes or {})
    pass_name = attrs.get("pass", "Seed")
    logger.info("aria interview room=%s pass=%s identity=%s", ctx.room.name, pass_name, participant.identity)

    session = AgentSession(
        vad=silero.VAD.load(),
        stt=openai.STT(
            model=os.getenv("WHISPER_MODEL", "Systran/faster-whisper-tiny.en"),
            base_url=WHISPER_BASE,
            api_key=os.getenv("WHISPER_API_KEY", "whisper"),
        ),
        llm=resolve_llm(),
        tts=openai.TTS(
            model="edge-tts",
            voice=TTS_VOICE,
            base_url=TTS_BASE,
            api_key=os.getenv("TTS_API_KEY", "tts"),
        ),
    )

    await session.start(agent=AriaInterviewAgent(pass_name=pass_name), room=ctx.room)
    await session.generate_reply(
        instructions="Greet them briefly as Aria, then ask one question about a specific event they lived through — a day, a place, who was there, what happened."
    )


if __name__ == "__main__":
    cli.run_app(WorkerOptions(entrypoint_fnc=entrypoint, agent_name="aria-interview"))
