# AI Life Archive

## Engineering Charter & AI Development Lifecycle

### Vision

Build an AI-powered personal history platform that accompanies an
individual throughout life, continuously learning about experiences,
relationships, beliefs, and memories while preserving the original
source material.

The product is **not** an autobiography generator. It is a lifelong
knowledge system capable of producing biographies, memoirs,
documentaries, timelines, family histories, and conversational
experiences.

## Guiding Principles

-   Independently designed.
-   Study prior art (Lorevox, StorySage, Storyworth, Remento, Immich)
    without reproducing protected implementation details.
-   Create original code, prompts, schemas, APIs, workflows, and UX.

## Product Philosophy

The AI should become curious rather than ask canned questions. It
measures its own understanding, identifies knowledge gaps, and asks
follow-up questions that are grounded in years of accumulated context.

## Core Concept

The canonical artifact is the **Life Graph**, not transcripts or
documents.

Evidence flow:

Audio → Transcript → Extracted Facts → Life Graph → Narratives

Every generated statement retains provenance to supporting evidence.

## Life Graph

Core domains include:

-   People
-   Relationships
-   Events
-   Places
-   Organizations
-   Beliefs
-   Goals
-   Memories
-   Conversations
-   Media

Time is first-class. Beliefs evolve rather than overwrite prior beliefs.

## Curiosity Engine

After each interview:

1.  Extract knowledge.
2.  Resolve entities.
3.  Detect contradictions.
4.  Measure coverage.
5.  Identify knowledge gaps.
6.  Plan future interviews.

## Media Strategy

Use external providers instead of duplicating photo libraries.

Primary provider:

-   Immich

Future providers:

-   Apple Photos
-   Google Photos
-   OneDrive
-   Local filesystem

## Photo-Driven Interviews

Display meaningful historical photographs and ask:

-   What do you remember?
-   Who is here?
-   Why were you there?
-   What happened before and after?

Prioritize underrepresented years, poorly documented relationships,
major life transitions, travel, weddings, births, and career milestones.

## Timeline

Link events to people, places, photos, audio, and documents.

## Semantic Search

Examples:

-   Tell me every story involving Grandpa.
-   Show every fishing trip.
-   What changed about my views on retirement?

## Outputs

-   Autobiography
-   Memoir
-   Family history
-   Children's stories
-   Documentary script
-   Interactive AI interview
-   Travel journal

## Privacy

-   Self-hosted first
-   User owns all data
-   Cloud optional
-   No advertising
-   No training on personal memories
-   Portable archive

## Suggested Technology

Backend: - ASP.NET Core (.NET 10) - PostgreSQL - Redis

Frontend: - Blazor PWA

AI: - Provider abstraction - Ollama - OpenAI-compatible APIs

Speech: - Whisper-compatible STT - Pluggable TTS

## AI Development Lifecycle

This is the original outline. The steps to follow for every change are in
[DEVELOPMENT_WORKFLOW.md](DEVELOPMENT_WORKFLOW.md), which wins where the two
differ.

1.  Problem Definition
2.  Architecture Exploration
3.  Technical Design
4.  Implementation
5.  Automated AI Review
6.  Testing
7.  Documentation
8.  Operational Validation
9.  Knowledge Capture
10. Continuous Refinement

## Architectural Boundary

Study existing systems as prior art.

Do not copy protected implementation details.

Develop original code, prompts, schemas, workflows, APIs, and user
experience.

## Product Identity

**An AI that spends decades getting to know you.**

The autobiography is simply one expression of a much richer,
evidence-backed understanding of a person's life.
