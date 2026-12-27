# ---- css ----
FROM node:22-alpine AS css
WORKDIR /src
COPY app/package.json app/package-lock.json ./
RUN npm ci
COPY app/ .
RUN npm run build

# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY app/ .
COPY --from=css /src/wwwroot/tailwind.css wwwroot/
RUN dotnet publish PartySnaps.Web.csproj -c Release -o /app -p:SkipTailwind=true

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
# Map voor de aanmeldsleutels; het volume neemt deze rechten over
RUN mkdir /keys && chown $APP_UID /keys
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "PartySnaps.Web.dll"]
