cask "nuget-desktop" do
  arch arm: "arm64", intel: "x64"

  version "1.2.0"
  sha256 arm:   "b804a114d3bccac9463729321a831d4b98314005c1e7c771668f6daeddc0c7c6",
         intel: "ed882468978ae32559b2441e2560a9bb753a51b0b2b36a800a79492aa672f153"

  url "https://github.com/nicocossiom/nuget-desktop/releases/download/v#{version}/NuGetDesktop-#{version}-osx-#{arch}.dmg"
  name "NuGet Desktop"
  desc "Browse, inspect, compare and publish NuGet packages"
  homepage "https://github.com/nicocossiom/nuget-desktop"

  app "NuGet Desktop.app"
end
