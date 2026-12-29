cask "nuget-desktop" do
  arch arm: "arm64", intel: "x64"

  version "1.1.0"
  sha256 arm:   "20df10cfa79227bc871c1ac6ee4ddd6dcd3c17cd1e11f2ce06ed3321b55e3548",
         intel: "f91b0d76f1965d2b4bacb8c29ebff98ba5c22097697f74ec8182a6f48b670970"

  url "https://github.com/nicocossiom/nuget-desktop/releases/download/v#{version}/NuGetDesktop-#{version}-osx-#{arch}.dmg"
  name "NuGet Desktop"
  desc "Browse, inspect, compare and publish NuGet packages"
  homepage "https://github.com/nicocossiom/nuget-desktop"

  app "NuGet Desktop.app"
end
