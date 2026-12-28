# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
USER root
RUN mkdir -p /app/SharedUploads && chown -R $APP_UID:$APP_UID /app/SharedUploads
USER $APP_UID
ENV FileStorage__UploadPath=/app/SharedUploads
EXPOSE 8080
EXPOSE 8081


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["MagizinePublic.Api/MagizinePublic.Api.csproj", "MagizinePublic.Api/"]
COPY ["Magizine.DataBase/Magizine.DataBase.csproj", "Magizine.DataBase/"]
COPY ["Magizine.Shared/Magizine.Shared.csproj", "Magizine.Shared/"]
RUN dotnet restore "./MagizinePublic.Api/MagizinePublic.Api.csproj"
COPY . .
WORKDIR "/src/MagizinePublic.Api"
RUN dotnet build "./MagizinePublic.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./MagizinePublic.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MagizinePublic.Api.dll"]
