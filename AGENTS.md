# Project
This project is a small desktop application for someone who owns an audio CD and wants audio files of the CD with correctly tagged metadata such as album art and titles. 

The normal workflow is:

**Insert CD → retrieve album information → review → choose destination → rip.**

# Setup
- If possible try to recreate everything using docker-compose so that it is easy to run across device without any dependencies.

# Sub-agents

- For code-review tasks, delegate to `code_reviewer`, defined in `.codex/agents/code_reviewer.toml`.
- Use this agent only to review code and report findings. Implementation, fixes, and other tasks remain with the main agent.
