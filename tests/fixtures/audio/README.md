# Test audio fixtures

| File | Source | Expected content (approx.) |
|------|--------|----------------------------|
| `jfk.wav` | [whisper.cpp samples](https://github.com/ggerganov/whisper.cpp/tree/master/samples) | JFK: “ask not what your country can do for you…” |

Used by API/application STT tests.
When `Speech:SttBaseUrl` is unset, the API still accepts the upload and returns the configured-unavailable message — proving the upload path works with real WAV bytes.
When a Whisper-compatible STT is configured, the transcript should contain `ask not` / `Americans`.
