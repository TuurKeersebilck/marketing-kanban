import { mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import { defineComponent, h } from "vue";
import NewBoardFields from "../NewBoardFields.vue";

describe("NewBoardFields", () => {
  it("has labels for its own fields, also when it is on the page twice", () => {
    // Importing a board (#255) with the Create board dialog open over it.
    const fields = () => h(NewBoardFields, { name: "", prefix: "", touched: false, error: null });
    const wrapper = mount(defineComponent(() => () => [fields(), fields()]));
    const ids = ["name", "prefix"].flatMap((field) => wrapper.findAll(`[data-testid=board-${field}]`).map((input) => input.attributes("id")));
    expect(new Set(ids).size).toBe(4);
    const [name, otherName, prefix, otherPrefix] = ids;
    expect(wrapper.findAll("label").map((label) => label.attributes("for"))).toEqual([name, prefix, otherName, otherPrefix]);
  });
});
