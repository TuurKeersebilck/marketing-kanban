/**
 * Full page loads, not router pushes: they drop every store, so nothing of the previous user
 * (boards, permissions) survives into the next sign-in on the same tab. An object so tests can spy on it.
 */
export const browser = {
  assign(url: string) {
    window.location.assign(url);
  },
  /** Also where the address has a hash: assigning the same address again would only jump to it. */
  reload() {
    window.location.reload();
  },
};
