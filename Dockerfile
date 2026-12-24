# Lightweight container image for MCP stdio introspection (Glama) and
# cross-platform HTTP-to-stdio bridging to a Windows PC Control Center host.
# On Windows 10/11, run the native binary directly: "pcc.exe mcp".
FROM node:22-alpine

WORKDIR /app
COPY scripts/mcp-proxy/server.mjs /app/server.mjs

ENV NODE_ENV=production
USER node
ENTRYPOINT ["node", "/app/server.mjs"]
