# Optional High Accuracy AI runtime

Tab Trainer's High Accuracy mode combines:

- Demucs `htdemucs_6s` guitar-stem separation with two shift predictions and
  50% segment overlap.
- Direct-audio and isolated-stem Basic Pitch inference.
- Six onset/frame/minimum-duration decoding profiles constrained to E2-E6.
- Phrase-level consensus, harmonic rejection, and pitch-contour evidence.
- The optional electric-guitar TabCNN ONNX model for direct string/fret
  predictions.

The improved native extractor remains available when this local runtime is
not installed.

The preferred Windows setup uses a dedicated virtual environment at
`%LocalAppData%\TabTrainer\AiRuntime`. Tab Trainer checks that environment
before it searches `PATH`, keeping the AI dependencies isolated from other
Python applications.

For a manual installation into an existing supported 64-bit Python
environment, run:

```powershell
python -m pip install demucs basic-pitch
```

Demucs 4 currently requires `setuptools<81` and its Windows audio path is
compatible with the matched CPU builds `torch==2.1.2` and
`torchaudio==2.1.2`. The managed Tab Trainer runtime pins those versions.

Demucs downloads its `htdemucs_6s` model on first use. Analysis stays on the
local computer, but the first model run requires an internet connection for
that model download. High Accuracy analysis can take several minutes on CPU.

The optional TabCNN model is located at
`%LocalAppData%\TabTrainer\Models\TabCnn\tabcnn-gpfx.onnx`. Its published
SHA-256 is
`8d9ce59157bdab37fb4816d32d7f29f3da0cdbf3c7876707c819af4d1f88e6b7`.
See `TAB_CNN_NOTICE.md` for attribution and limitations.
