# syntax=docker/dockerfile:1
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY Directory.Build.props ./
COPY src/JellyPollTgBot/JellyPollTgBot.csproj src/JellyPollTgBot/
RUN dotnet restore src/JellyPollTgBot/JellyPollTgBot.csproj -a $TARGETARCH
COPY src/ src/
RUN dotnet publish src/JellyPollTgBot/JellyPollTgBot.csproj -c Release -a $TARGETARCH --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "JellyPollTgBot.dll"]
