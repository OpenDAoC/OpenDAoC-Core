import { useEffect, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { toast } from "react-toastify";
import {
  getGuildFinderListings,
  GUILD_FOCUS_TAGS,
  GUILD_PITCH_MAX_LENGTH,
  guildFinderQueryKey,
  GuildAccess,
  GuildApplicant,
  GuildListing,
  GuildListingForm,
  manageGuildApplication,
  registerGuildListing,
  removeGuildListing,
} from "../api/guildFinder";
import { BTTextButton } from "../design-system";
import { formatActiveRanges } from "./timezone";
import { guildPanelClass, SectionTitle, ToggleChip } from "./ui";

const emptyForm: GuildListingForm = {
  access: "Private",
  bio: "",
  tags: [],
};

const toggle = (list: string[], value: string) =>
  list.includes(value) ? list.filter((v) => v !== value) : [...list, value];

const formFromListing = (listing: GuildListing): GuildListingForm => ({
  access: listing.access,
  bio: listing.bio,
  tags: listing.tags,
});

const errorText = (error: unknown, fallback: string) =>
  error instanceof Error ? error.message : fallback;

interface Props {
  guildId: string;
  guildName: string;
  isLeader: boolean;
  characterId?: string;
  onPendingChange?: (count: number) => void;
}

/** Recruitment tab: the guild's finder listing and its incoming applicants. */
export default function GuildRecruitment({
  guildId,
  guildName,
  isLeader,
  characterId,
  onPendingChange,
}: Props) {
  const listingsQuery = useQuery({
    queryKey: guildFinderQueryKey,
    queryFn: getGuildFinderListings,
    retry: false,
    staleTime: 30000,
  });

  const listing = listingsQuery.data?.find((g) => g.id === guildId);
  // The API grants listing removal and applicant access to the listed
  // leader's account, independently of the current character's guild rank.
  const ownsListing = Boolean(listing?.isOwnGuild);
  const [form, setForm] = useState<GuildListingForm>(emptyForm);
  const [dirty, setDirty] = useState(false);

  useEffect(() => {
    if (!dirty) {
      setForm(listing ? formFromListing(listing) : emptyForm);
    }
  }, [listing, dirty]);

  const applicants = ownsListing ? (listing?.pendingApplicants ?? []) : [];
  useEffect(() => {
    onPendingChange?.(applicants.length);
  }, [applicants.length, onPendingChange]);

  const update = (patch: Partial<GuildListingForm>) => {
    setDirty(true);
    setForm((current) => ({ ...current, ...patch }));
  };

  const save = async () => {
    if (!isLeader || !characterId) {
      return;
    }
    if (!form.bio.trim()) {
      toast.error("Add a short pitch before listing your guild.");
      return;
    }
    if (form.bio.trim().length > GUILD_PITCH_MAX_LENGTH) {
      toast.error(
        `Keep the pitch to ${GUILD_PITCH_MAX_LENGTH} characters or fewer.`,
      );
      return;
    }
    try {
      await registerGuildListing(guildName, characterId, {
        ...form,
        bio: form.bio.trim(),
      });
      toast.success(listing ? "Listing updated." : "Guild listed.");
      setDirty(false);
      await listingsQuery.refetch();
    } catch (error) {
      toast.error(errorText(error, "Could not save listing."));
    }
  };

  const remove = async () => {
    if (!listing || !ownsListing) {
      return;
    }
    try {
      await removeGuildListing(listing.id);
      toast.success("Listing removed from the Guild Finder.");
      setDirty(false);
      setForm(emptyForm);
      await listingsQuery.refetch();
    } catch (error) {
      toast.error(errorText(error, "Could not remove listing."));
    }
  };

  const decide = async (applicant: GuildApplicant, accepted: boolean) => {
    if (!listing || !ownsListing) {
      return;
    }
    try {
      await manageGuildApplication(listing.id, applicant.id, accepted);
      toast.success(
        `${applicant.characterName} ${accepted ? "accepted" : "declined"}.`,
      );
      await listingsQuery.refetch();
    } catch (error) {
      toast.error(errorText(error, "Could not update application."));
    }
  };

  const disabled =
    !isLeader ||
    !characterId ||
    listingsQuery.isPending ||
    listingsQuery.isError;

  return (
    <div className="grid min-h-0 flex-1 grid-cols-[1fr_1.15fr] gap-3 px-3">
      <section
        className={`${guildPanelClass} flex min-h-0 flex-col gap-4 overflow-y-auto p-4`}
      >
        <div className="flex items-center justify-between">
          <SectionTitle>Finder Listing</SectionTitle>
          <span
            className={`text-sm ${listing ? "text-green-400" : "text-neutral-400"}`}
          >
            {listing ? "Listed in the Guild Finder" : "Not listed"}
          </span>
        </div>

        <div className="flex flex-col gap-[6px]">
          <span className="text-[13px] text-neutral-400">Focus</span>
          <div className="flex flex-wrap gap-[6px]">
            {GUILD_FOCUS_TAGS.map((tag) => (
              <ToggleChip
                key={tag}
                label={tag}
                on={form.tags.includes(tag)}
                disabled={disabled}
                onClick={() => update({ tags: toggle(form.tags, tag) })}
              />
            ))}
          </div>
        </div>

        <div className="flex gap-6">
          <div className="flex flex-col gap-[6px]">
            <span className="text-[13px] text-neutral-400">Joining</span>
            <div className="flex">
              {(["Private", "Open"] as GuildAccess[]).map((access) => (
                <button
                  key={access}
                  type="button"
                  disabled={disabled}
                  onClick={() => update({ access })}
                  className={`-ml-px h-[38px] border px-[14px] text-sm first:ml-0 ${
                    form.access === access
                      ? "relative border-[#d9b770]/60 bg-[#d9b770]/10 text-[#f1d08a]"
                      : "border-neutral-600/65 bg-black/35 text-neutral-400 hover:text-white"
                  }`}
                >
                  {access === "Open" ? "Open" : "Application"}
                </button>
              ))}
            </div>
          </div>
        </div>

        <div className="flex min-h-[90px] flex-1 flex-col gap-[6px]">
          <label htmlFor="guild-pitch" className="text-[13px] text-neutral-400">
            Pitch
          </label>
          <textarea
            id="guild-pitch"
            disabled={disabled}
            maxLength={GUILD_PITCH_MAX_LENGTH}
            className="bt-border w-full flex-1 resize-none bg-black/40 px-[10px] py-2 text-sm leading-[1.45] text-neutral-100 outline-none placeholder:text-neutral-500"
            placeholder="Tell players what your guild is about."
            value={form.bio}
            onChange={(event) => update({ bio: event.target.value })}
          />
        </div>

        <div className="flex items-center justify-between gap-2">
          <span className="text-[13px] text-neutral-500">
            {isLeader
              ? "Changes appear in the Guild Finder after saving."
              : "Only guild leaders can edit the listing."}
          </span>
          <div className="flex gap-2">
            {listing && (
              <BTTextButton
                colorScheme="default"
                variant="danger"
                disabled={!ownsListing}
                onClick={() => void remove()}
              >
                Unlist
              </BTTextButton>
            )}
            <BTTextButton
              colorScheme="yellow"
              disabled={disabled}
              onClick={() => void save()}
            >
              {listing ? "Save Listing" : "List Guild"}
            </BTTextButton>
          </div>
        </div>
      </section>

      <section className={`${guildPanelClass} flex min-h-0 flex-col`}>
        <div className="flex items-center justify-between px-4 pb-2 pt-4">
          <SectionTitle>Applicants</SectionTitle>
          <span className="text-[13px] text-neutral-400">
            {!ownsListing
              ? ""
              : applicants.length === 0
                ? "All caught up"
                : `${applicants.length} waiting`}
          </span>
        </div>
        <div className="flex min-h-0 flex-1 flex-col gap-[10px] overflow-y-auto px-4 pb-4">
          {applicants.length === 0 && (
            <div className="bt-border border-dashed p-8 text-center text-sm text-neutral-400">
              {listing
                ? ownsListing
                  ? "No pending applications."
                  : "Only the listing owner's account can review applications."
                : "List your guild to start receiving applications."}
            </div>
          )}
          {applicants.map((applicant) => (
            <div
              key={applicant.id}
              className="bt-border flex flex-col gap-2 bg-black/30 p-3"
            >
              <div className="flex items-baseline justify-between gap-2">
                <span className="ysabeauBold text-base text-neutral-100">
                  {applicant.characterName}
                </span>
                {applicant.appliedAt && (
                  <span className="text-[13px] text-neutral-500">
                    {applicant.appliedAt}
                  </span>
                )}
              </div>
              <span className="text-sm text-[#cfc6ba]">
                Level {applicant.level} {applicant.className}
                {applicant.realmRank ? ` · ${applicant.realmRank}` : ""}
                {applicant.activeHoursUtc?.length
                  ? ` · plays ${formatActiveRanges(applicant.activeHoursUtc)}`
                  : ""}
              </span>
              {applicant.note && (
                <p className="m-0 text-sm leading-[1.45] text-neutral-100">
                  {applicant.note}
                </p>
              )}
              <div className="flex justify-end gap-2">
                <BTTextButton
                  height={26}
                  variant="danger"
                  disabled={!ownsListing}
                  onClick={() => void decide(applicant, false)}
                >
                  Decline
                </BTTextButton>
                <BTTextButton
                  height={26}
                  colorScheme="yellow"
                  disabled={!ownsListing}
                  onClick={() => void decide(applicant, true)}
                >
                  Accept
                </BTTextButton>
              </div>
            </div>
          ))}
        </div>
      </section>
    </div>
  );
}
