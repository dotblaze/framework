---
name: mcp-development
description: Build an MCP server or client inside this application with DotBlaze.Mcp. Use it for tools, resources, and prompts that the application offers to AI clients. It is not about the dotblaze-boost server itself.
---

# MCP servers

Create the parts with `dotblaze make:mcp-server <Name>`, `make:mcp-tool`, `make:mcp-resource`, and `make:mcp-prompt`. Generated files are in `app/Mcp`.

- A server lists its tools, resources, and prompts. Register it in a provider's `Boot`: `Mcp.Web<ShopServer>(app, "/mcp/shop")` for HTTP, or `Mcp.Local<ShopServer>("shop")` for `mcp:start shop`.
- Describe each tool and each parameter with `[Description]`: that text is all the model knows about them.
- Protect an HTTP server with middleware, and authorize inside the tool as in a controller. Never return more than the user may see.
- Test a tool over the real protocol with `DotBlaze.Mcp.Testing.TestServer`.

Look up the details with `search-docs`, for example `["mcp server tools", "mcp authentication", "mcp testing"]`.
