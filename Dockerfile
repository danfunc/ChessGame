FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Web/ChessGame.Web.csproj Web/
RUN dotnet restore Web/ChessGame.Web.csproj

COPY PlayerColor.cs ./
COPY Board/ Board/
COPY Piece/ Piece/
COPY GameManagement/ GameManagement/
COPY Web/ Web/

RUN dotnet publish Web/ChessGame.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

RUN mkdir -p /data && chown 1654:1654 /data
COPY --from=build --chown=1654:1654 /app/publish ./

USER 1654

ENTRYPOINT ["dotnet", "ChessGame.Web.dll"]
