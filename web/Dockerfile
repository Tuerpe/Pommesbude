# Build-Kontext ist das Projektverzeichnis (siehe docker-compose.yml), damit app/, client/, docs/ und VERSION
# in das Client-Paket gepackt werden koennen, das die Website unter /client/pommesbude-client.zip ausliefert.
# Stufe 1: die Windows-App (app/, C# fuer .NET Framework 4.6.2 + WebView2) bauen. Das geht auch unter Linux,
# weil nur kompiliert wird; heraus kommen Pommesbude.exe und die WebView2-Bibliotheken fuer das Client-Paket.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS appbuild
WORKDIR /src
COPY VERSION ./VERSION
COPY app ./app
RUN dotnet build app/Pommesbude.csproj -c Release -nologo -v q -p:EnableWindowsTargeting=true  && mkdir /out && cd app/bin  && cp Pommesbude.exe Pommesbude.exe.config Microsoft.Web.WebView2.Core.dll Microsoft.Web.WebView2.WinForms.dll WebView2Loader.dll /out/

FROM node:24-alpine
WORKDIR /app
ENV NODE_ENV=production
RUN apk add --no-cache zip
COPY web/package.json ./
RUN npm install --omit=dev --no-audit --no-fund
COPY web/server.js web/db.js ./
COPY web/public ./public
COPY VERSION ./VERSION
# Client-Paket bauen: app/ (Pommesbude.exe) + client/ (Setup, Launcher, OBS-Vorlagen) + Anleitungen + VERSION + relay.example.json
COPY --from=appbuild /out ./pkg/app
COPY client ./pkg/client
COPY docs/ANLEITUNG.md docs/GUIDE.md ./pkg/
COPY relay.example.json Setup.cmd ./pkg/
RUN cp VERSION pkg/VERSION && mkdir -p public/client && cd pkg && zip -qr ../public/client/pommesbude-client.zip . && cd .. && rm -rf pkg
RUN mkdir -p /data
VOLUME ["/data"]
EXPOSE 3000
CMD ["node", "server.js"]
