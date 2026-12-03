FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GroceryHelper.sln .
COPY src/GroceryHelper.Core/GroceryHelper.Core.csproj src/GroceryHelper.Core/
COPY src/GroceryHelper.Telegram/GroceryHelper.Telegram.csproj src/GroceryHelper.Telegram/
COPY tests/GroceryHelper.Core.Tests/GroceryHelper.Core.Tests.csproj tests/GroceryHelper.Core.Tests/
COPY tests/GroceryHelper.Telegram.Tests/GroceryHelper.Telegram.Tests.csproj tests/GroceryHelper.Telegram.Tests/
RUN dotnet restore
COPY . .
ARG VERSION=0.0.0
RUN dotnet publish src/GroceryHelper.Telegram/GroceryHelper.Telegram.csproj -c Release -o /app --no-restore -p:Version=${VERSION}

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    Database__Path=/data/grocery.db
VOLUME /data
ENTRYPOINT ["dotnet", "GroceryHelper.Telegram.dll"]
