# Snake with reinforcement learning

A small neural network learns to play Snake by trial and error. It sees where the food is, where it is heading and whether the next step is dangerous, and it is rewarded for eating and punished for dying. Written in PyTorch, with the game in Pygame.

```bash
git clone https://github.com/KirilShy/AI-Projects.git
cd AI-Projects/ai-snake-rl
pip install -r requirements.txt
python agent.py
```

A window opens with the game, and a chart shows the score after each round.

| File | |
|---|---|
| `game.py` | The game and its rewards |
| `agent.py` | What the agent sees, its memory and the training loop |
| `model.py` | The network and one Q-learning step |
| `helper.py` | The chart |

The design and most of the code follow Patrick Loeber's tutorial [snake-ai-pytorch](https://github.com/patrickloeber/snake-ai-pytorch). I worked through it to understand Q-learning.
