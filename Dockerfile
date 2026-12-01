# Backend image for Azure Container Apps. Build from the repository root: docker build -t nodus-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first, so the restore layer is reused while only code changes.
COPY global.json ./
COPY Nodus.Api/Nodus.Api.csproj Nodus.Api/
COPY Nodus.Application/Nodus.Application.csproj Nodus.Application/
COPY Nodus.Domain/Nodus.Domain.csproj Nodus.Domain/
COPY Nodus.Infrastructure/Nodus.Infrastructure.csproj Nodus.Infrastructure/
COPY Nodus.Agent/Nodus.Agent.csproj Nodus.Agent/
RUN dotnet restore Nodus.Api/Nodus.Api.csproj

COPY . .
RUN dotnet publish Nodus.Api/Nodus.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# The base image listens on 8080 and provides a non-root user.
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Nodus.Api.dll"]
