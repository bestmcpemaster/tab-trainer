# Guitar TabCNN model notice

Tab Trainer can optionally use `tabcnn-gpfx.onnx`, an ONNX export of the
GuitarProFX-augmented TabCNN guitar-tablature model.

- Model distribution: https://huggingface.co/cstr/tabcnn-onnx
- Upstream GuitarProFX weights: https://zenodo.org/records/11406378
- License: Creative Commons Attribution 4.0 (CC BY 4.0)
- Expected local filename:
  `%LocalAppData%\TabTrainer\Models\TabCnn\tabcnn-gpfx.onnx`

Attribution:

- Xi, Bittner, Pauwels, Ye, and Bello, "GuitarSet: A Dataset for Guitar
  Transcription," ISMIR 2018.
- Wiggins and Kim, "Guitar Tablature Estimation with a Convolutional Neural
  Network," ISMIR 2019.
- Pedroza et al., "Leveraging Real Electric Guitar Tones and Effects to
  Improve Robustness in Guitar Tablature Transcription Modeling," DAFx 2024.

The model card reports approximately 0.59 frame-level tablature F1 on the
real-electric EGSet12 evaluation. Tab Trainer therefore uses this model as one
source of evidence in an ensemble and does not represent its output as ground
truth.
