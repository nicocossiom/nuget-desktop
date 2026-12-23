# Example.Engine

A **fast parser** for .NET with *streaming support*, `ReadAsync` and [documentation](https://example.org/docs).
Use it with your existing pipelines.

## Video examples

**Local file** · Eight-second test pattern bundled with the playground

<video src="demo.mp4" poster="demo.jpg"></video>

**Remote stream** · Flower clip from MDN. Press Play to connect.

[Flower](https://developer.mozilla.org/shared-assets/videos/flower.mp4)

**Hosted videos** · Press Play to check available qualities, or open in your browser

[YouTube · Big Buck Bunny](https://www.youtube.com/watch?v=aqz-KE-bpKQ)

[Vimeo · The New Vimeo Player](https://vimeo.com/76979871)

## Quick start

1. Install the package
2. Choose a mode
   - Buffered for small inputs
   - Streaming for larger files

> **Tip** — Keep the stream open until the last record has been read.

```csharp
using var engine = new Engine();
await engine.ReadAsync(stream, cancellationToken);
```

| Target | Status | Downloads |
| :----- | :-----: | -------: |
| `net10.0` | **Stable** | 14,275 |
| .NET Standard 2.0 | Maintenance | 807 |

---

### Release notes

- [x] Support cancellation
- [ ] Add more examples

![Build status](https://img.shields.io/badge/build-passing-green.svg) ![Unavailable](missing.png) · [See the latest release notes for migration guidance and breaking changes](https://example.org/news)

## Delivery

```mermaid Package lifecycle
flowchart LR
    Build --> Test --> Publish
```
