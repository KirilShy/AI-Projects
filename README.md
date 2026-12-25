# AI Projects

One larger simulation and the smaller projects I learned machine learning with. Each folder stands on its own and has its own README.

## NS World Simulator

[`ns-world-simulator`](ns-world-simulator/) · Unity 6, C#

A city that runs by itself. 120 people follow daily schedules, 80 vehicles keep their distance and stop at crossings, and 31 robots clean, deliver and repair.

The interesting part is how the robots get their work. The city creates jobs, such as a full bin or a broken street lamp, and robots bid for them by priority, distance and battery. A language model running on the same computer can take over as dispatcher and explain each choice in one line. The game checks every assignment it makes, and if the model isn't running, the robots go back to bidding.

Start with the [architecture](ns-world-simulator/docs/ARCHITECTURE.md).

## Learning projects

| Project | What it is | Result |
|---|---|---|
| [`kaggle-titanic`](kaggle-titanic/) | Survival prediction with scikit-learn: engineered features, gradient boosting and a family-group rule | 85.0% in repeated cross-validation, against 78.7% for the simplest rule |
| [`brain-tumor-mri-classifier`](brain-tumor-mri-classifier/) | A small PyTorch network for four classes of MRI images. An exercise, not a medical tool | 96.57% on the test set |
| [`mnist-cnn-keras`](mnist-cnn-keras/) | Handwritten digits with Keras | 98.28% on the test set |
| [`flower-image-classification`](flower-image-classification/) | Flower photos with TensorFlow | |
| [`ai-snake-rl`](ai-snake-rl/) | A network that learns to play Snake by reinforcement learning | |
| [`john-assistant`](john-assistant/) | A desktop assistant with voice input and speech, my first project with a language model API | |
