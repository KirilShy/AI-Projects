# AI-Projects

A consolidated collection of AI/ML projects, each in its own subdirectory.

## Projects

### [ns-world-simulator](ns-world-simulator/)
Unity 6 (URP) city simulation where autonomous cleaning, delivery and repair robots keep a living city running. 120 citizens with daily schedules, 80 cars driven by the Intelligent Driver Model, and a robot fleet that bids for jobs on a task board, optionally dispatched by a local LLM (Qwen 2.5 7B via Ollama) that explains each assignment. Includes a first-person walk mode, menus, and fully procedural sound.

### [brain-tumor-mri-classifier](brain-tumor-mri-classifier/)
PyTorch CNN for detecting brain tumors from MRI scans. Trains and evaluates end-to-end in a Jupyter notebook with GPU (CUDA) support, achieving 96.57% test accuracy on 128×128 images.

### [flower-image-classification](flower-image-classification/)
CNN-based image classifier built with TensorFlow/Keras that identifies flower species from photos.

### [mnist-cnn-keras](mnist-cnn-keras/)
Keras/TensorFlow CNN for handwritten digit recognition on MNIST, achieving ~98.28% test accuracy with only a few minutes of training.

### [ai-snake-rl](ai-snake-rl/)
A Snake-playing agent trained with reinforcement learning, with a Pygame environment and a modular agent/model/training loop.

### [kaggle-titanic](kaggle-titanic/)
Kaggle Titanic survival prediction with scikit-learn. Feature engineering (titles, fare per person, group size), a gradient-boosting pipeline and a woman-child family-group rule reach ~85.0% cross-validated accuracy.

### [john-assistant](john-assistant/)
A modular personal AI assistant built from scratch, supporting multi-turn chat, a GUI, voice input (Whisper), and natural text-to-speech (ElevenLabs).
