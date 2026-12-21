import { adminVersion } from "./version.mjs";

export default {
  define: { __ADMIN_VERSION__: JSON.stringify(adminVersion) },
};
