# Repository Guidelines

## Project Structure & Module Organization

This repository currently contains no application source, tests, or assets. As the project takes shape, group production code by feature or module, keep tests in a clearly named test directory, and place static assets alongside the module that uses them. Document the resulting layout in the README.

## Build, Test, and Development Commands

No build system or local development commands are defined yet. When introducing one, document the prerequisites and exact commands for installing dependencies, building, running, and testing in the README. Prefer reproducible commands that work from the repository root.

## Coding Style & Naming Conventions

Follow the conventions of the language and framework introduced by the project. Use consistent indentation and descriptive names; keep file and directory names aligned with the conventions of their ecosystem. Add and document an automated formatter or linter when the first implementation is added.

## Testing Guidelines

Add tests for new behavior and regression fixes using the project's chosen test framework. Name tests so their purpose and expected behavior are clear, and document how to run the full suite and individual tests. No coverage target is currently defined.

## Commit & Pull Request Guidelines

No Git history is available here to establish a commit convention. Write concise, imperative commit subjects that describe the change. Pull requests should explain the purpose and behavior of the change, link relevant issues, and list the checks performed. Include screenshots when user-facing visuals change.

## Security & Configuration

Do not commit credentials, access tokens, or machine-specific configuration. Document required environment variables and provide example configuration without real secrets.
