const webpackMerge = require("webpack-merge");
const path = require("path");
const fs = require("fs");
const spawn = require("child_process").spawn;

const baseWebpackConfig = require("@kentico/xperience-webpack-config");

/**
 * Dev server scheme: HTTP by default, HTTPS (with the ASP.NET Core dev certificate) when
 * ADMIN_CLIENT_HTTPS is "true". It must match the Proxy entry in
 * examples/DancingGoat/appsettings.Development.json (CMSAdminClientModuleSettings "UseSSL"),
 * which must be true when DancingGoat runs over HTTPS (for example, for OAuth sign-in).
 * An environment variable, so `aspire run` sets it from "UseSSL" and the setting has one source.
 */
const useHttps = process.env.ADMIN_CLIENT_HTTPS === "true";

module.exports = (opts, argv) => {
  const baseConfig = (webpackConfigEnv, argv) => {
    return baseWebpackConfig({
      // Must match RegisterClientModule(org, project) on the backend
      // and AdminOrgName/ProjectName in the .csproj
      orgName: "kentico",
      projectName: "xperience-integrations-lucene-admin",
      webpackConfigEnv,
      argv,
    });
  };

  // Production builds and HTTP dev servers need no certificate
  if (argv.mode === "production" || !useHttps) {
    return buildConfig(baseConfig, opts, argv);
  }

  const certPaths = getDotnetCertPaths();
  const { cert, key } = certPaths;

  return new Promise((resolve) => {
    // Skip cert/key creation if the cert/key exist
    // See: https://github.com/dotnet/aspnetcore/issues/58330#issuecomment-2423338006
    if (fs.existsSync(cert) && fs.existsSync(key)) {
      resolve(buildConfig(baseConfig, opts, argv, certPaths));

      return;
    }

    console.info("Creating aspnet core dev-certs");
    spawn(
      "dotnet",
      [
        "dev-certs",
        "https",
        "--export-path",
        cert,
        "--format",
        "Pem",
        "--no-password",
      ],
      { stdio: "inherit" },
    ).on("exit", (code) => {
      resolve(buildConfig(baseConfig, opts, argv, certPaths));
      if (code) {
        process.exit(code);
      }
    });
  });
};

function buildConfig(baseConfig, opts, argv, certPaths) {
  const projectConfig = {
    devtool: argv.mode === "production" ? false : "inline-source-map",
    module: {
      rules: [
        {
          test: /\.(js|ts)x?$/,
          exclude: [/node_modules/],
          loader: "babel-loader",
        },
      ],
    },
    output: {
      clean: true,
      /**
       * Separate chunks cause Xperience's admin to fail when loading the bundle
       * ("Expected 1 file for source path '/adminresources/.../entry.js'").
       * This setting forces the output to be a single chunk.
       * https://github.com/webpack/webpack/issues/12464#issuecomment-1911309972
       */
      chunkFormat: false,
    },
    // Required when running the admin client module in 'Proxy' mode.
    // Must match CMSAdminClientModuleSettings in examples/DancingGoat/appsettings.Development.json
    devServer: {
      port: 3074,
      server: certPaths
        ? {
            type: "https",
            options: { key: certPaths.key, cert: certPaths.cert },
          }
        : { type: "http" },
    },
  };

  return webpackMerge.merge(projectConfig, baseConfig(opts, argv));
}

/**
 * Retrieves the ASP.NET Core dev certificate paths
 */
function getDotnetCertPaths() {
  const baseFolder =
    process.env.APPDATA !== undefined && process.env.APPDATA !== ""
      ? `${process.env.APPDATA}/ASP.NET/https`
      : `${process.env.HOME}/.aspnet/https`;
  fs.mkdirSync(baseFolder, { recursive: true });

  const certificateName = process.env.npm_package_name;

  const cert = path.join(baseFolder, `${certificateName}.pem`);
  const key = path.join(baseFolder, `${certificateName}.key`);

  return { cert, key };
}
