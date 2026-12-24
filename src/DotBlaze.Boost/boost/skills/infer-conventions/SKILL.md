---
name: infer-conventions
description: Find the conventions of this application in its code and record them as project rules. Use it when the user asks to infer, document, or record how this project does things.
---

# Infer conventions

1. Read `.ai/rules/index.md`, if there is one, and do not repeat what it has.
2. Read a representative part of each area: models, controllers, requests and validation, authorization, jobs and events, views and Live components, database, console commands, tests. Then look for patterns of this project: base classes, shared helpers, folders, names.
3. Keep a convention only when most of the code follows it and it is not the framework's default. Describe what the code does, not what it should do. When the code is mixed, tell the user and record nothing.
4. Show the user the list, each item with two or three files as evidence, and ask which ones to record. Skip the question only when the user said so.
5. Record each approved one with the `record-rule` tool: a glob for the files, a short title, and the rule with its reason.
