{
  description = "NoaAtlas — Modular issue tracker and AI-collaborative CLI";

  inputs = {
    nixpkgs.url = "github:nixos/nixpkgs/nixos-unstable";
    flake-utils.url = "github:numtide/flake-utils";
  };

  outputs =
    {
      self,
      nixpkgs,
      flake-utils,
    }:
    let
      version = self.shortRev or self.dirtyShortRev or "dev";
      commit = self.shortRev or self.dirtyShortRev or "unknown";

      mkAtlas =
        pkgs:
        pkgs.buildGoModule {
          pname = "atlas";
          inherit version;
          src = ./cli;

          vendorHash = "sha256-YvSHTglhAg/rKunBXFDyq+kSUS8lhOrdQnw+x2MXdtY=";

          subPackages = [ "cmd/atlas" ];

          ldflags = [
            "-s"
            "-w"
            "-X noa-atlas/cli/internal/cli.Version=${version}"
            "-X noa-atlas/cli/internal/cli.Commit=${commit}"
          ];

          meta = with pkgs.lib; {
            description = "NoaAtlas command-line client for humans and AI agents";
            license = licenses.mit;
            mainProgram = "atlas";
          };
        };
    in
    flake-utils.lib.eachDefaultSystem (
      system:
      let
        pkgs = import nixpkgs { inherit system; };
        atlas = mkAtlas pkgs;
      in
      {
        packages = {
          inherit atlas;
          default = atlas;
        };

        apps = {
          atlas = flake-utils.lib.mkApp { drv = atlas; };
          default = flake-utils.lib.mkApp { drv = atlas; };
        };
      }
    )
    // {
      overlays.default = final: _prev: {
        atlas = self.packages.${final.stdenv.hostPlatform.system}.atlas;
      };
    };
}
