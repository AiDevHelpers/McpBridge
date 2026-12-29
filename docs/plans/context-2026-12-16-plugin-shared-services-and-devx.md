## goal 2026-12-29 00:09
Give plugins what plan B (migrating Container and WSL helpers) and AI authors need: logging through ILogger, declared config sections with secret keys kept out of the settings file, settings and policy contributions, hosted services, and an authoring kit (manifest generated from code, validator with stable error codes, analyzers, scaffold, docs, one-shot dev loop, AI author trial). Plugins never see the host's service collection; no behaviour a plugin does wrong may take down the server.

## problem 2026-12-29 01:09
User decisions 2026-12-28, unit 1: plugin capabilities are a fixed XSD enum (Process, Network, FilesOutsideData; Model added in schema 4). PluginApiVersion stays 1 despite removing IPluginContext.Configuration (alpha only).

