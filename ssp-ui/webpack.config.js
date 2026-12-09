// ssp-ui 构建配置：把 src/ 下的 TypeScript + React 打包成一个 ES 模块（StaticSceneryPloppables.mjs）。
//
// 运行前提：必须设置环境变量 CSII_USERDATAPATH（游戏的用户数据目录）。
// 产物不放在项目里，而是直接写进游戏的模组部署目录：
//   <CSII_USERDATAPATH>\Mods\StaticSceneryPloppables\
// 这样和 C# 那边的部署位置是同一个文件夹，游戏启动时一起加载。
const path = require("path");
const MOD = require("./mod.json");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");
const { CSSPresencePlugin } = require("./tools/css-presence");
const TerserPlugin = require("terser-webpack-plugin");
const gray = (text) => `\x1b[90m${text}\x1b[0m`;

// 「代码 + UI」混合模组的界面文件放在模组文件夹的根目录，和 C# 的 dll 并排
//（对照过已安装的 MoveIt：MoveIt.mjs 和 MoveIt.dll 在同一层）
const CSII_USERDATAPATH = process.env.CSII_USERDATAPATH;

if (!CSII_USERDATAPATH) {
  throw "CSII_USERDATAPATH environment variable is not set";
}

const OUTPUT_DIR = `${CSII_USERDATAPATH}\\Mods\\${MOD.id}`;

// 写进产物文件头的横幅（模组 id / 作者 / 版本），内容来自 mod.json
const banner = `
 * Cities: Skylines II UI Module
 *
 * Id: ${MOD.id}
 * Author: ${MOD.author}
 * Version: ${MOD.version}
 * Dependencies: ${MOD.dependencies.join(",")}
`;

module.exports = {
  mode: "production",
  stats: "none",          // 不打印冗长的模块清单，构建结束时只打印一行结果（见文件末尾的自定义插件）
  entry: {
    [MOD.id]: "./src/index.tsx",   // 产物文件名 = mod.json 里的 id
  },
  // externals：这些包不打包，运行时从 window 上按右边的名字取。
  // React 和各 cs2/* 模块由游戏自带，每个模组各自打一份会冲突且体积暴涨。
  externalsType: "window",
  externals: {
    react: "React",
    "react-dom": "ReactDOM",
    "cs2/modding": "cs2/modding",
    "cs2/api": "cs2/api",
    "cs2/bindings": "cs2/bindings",
    "cs2/l10n": "cs2/l10n",
    "cs2/ui": "cs2/ui",
    "cs2/input": "cs2/input",
    "cs2/utils": "cs2/utils",
    "cohtml/cohtml": "cohtml/cohtml",
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: "ts-loader",
        exclude: /node_modules/,
      },
      {
        // 样式：CSS Modules（类名自动加短哈希，避免和原版或其他模组撞名）
        test: /\.s?css$/,
        include: path.join(__dirname, "src"),
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                auto: true,
                exportLocalsConvention: "camelCase",
                localIdentName: "[local]_[hash:base64:3]",
              },
            },
          },
          "sass-loader",
        ],
      },
      {
        // 图片：原样输出到 images/ 目录（面板里的分区图标、工具栏图标就是走这条规则）
        test: /\.(png|jpe?g|gif|svg)$/i,
        type: "asset/resource",
        generator: {
          filename: "images/[name][ext][query]",
        },
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: ["node_modules", path.join(__dirname, "src")],   // 允许源码里用 "mods/xxx" 这种以 src 为根的写法引入
    alias: {
      "mod.json": path.resolve(__dirname, "mod.json"),
    },
  },
  output: {
    path: path.resolve(__dirname, OUTPUT_DIR),
    library: {
      type: "module",
    },
    // 资源（图片等）在游戏里的访问前缀：coui://ui-mods/<模组id>/images/xxx.svg
    publicPath: `coui://ui-mods/`,
  },
  optimization: {
    minimize: true,
    minimizer: [
      new TerserPlugin({
        // 压缩会剥掉注释，这里把上面定义的横幅保留下来写进文件头
        extractComments: {
          banner: () => banner,
        },
      }),
    ],
  },
  experiments: {
    outputModule: true,    // 输出 ES 模块而不是 CommonJS（游戏按 ES 模块加载）
  },
  plugins: [
    new MiniCssExtractPlugin(),
    new CSSPresencePlugin(),
    {
      // 自定义小插件：构建结束时打印一行「Built/Updated <模组id>」和输出目录
      apply(compiler) {
        let runCount = 0;
        compiler.hooks.done.tap("AfterDonePlugin", (stats) => {
          console.log(stats.toString({ colors: true }));
          console.log(`\n🔨 ${!runCount++ ? "Built" : "Updated"} ${MOD.id}`);
          console.log("   " + gray(OUTPUT_DIR) + "\n");
        });
      },
    },
  ],
};
