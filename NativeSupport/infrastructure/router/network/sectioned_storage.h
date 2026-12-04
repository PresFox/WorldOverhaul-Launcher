#pragma once

#include "router/navigation/navigation_reclamation.h"
#include <algorithm>
#include <array>
#include <cassert>
#include <compare>
#include <concepts>
#include <initializer_list>
#include <iterator>
#include <limits>
#include <map>
#include <optional>
#include <stdexcept>
#include <tuple>
#include <type_traits>
#include <utility>
#include <vector>

namespace wo_infrastructure::traffic {

// Specialize after the value type is complete, before instantiating storage
// factories, to drain large nested contents. This runs only at final retirement;
// it must not mutate shared children. Returning false resumes the same cursor.
template<class T> struct SectionedValueCleanup {
    static bool Reclaim(T& value,detail::ReclamationCursor& cursor,detail::ReclamationBudget& budget) noexcept {
        return detail::ReclaimNavigationObject(value,cursor,budget);
    }
};

// Drafts have vector slot arithmetic; published const copies share immutable
// payload pages. Copy/publish only after mutable references have been released:
// as with other COW containers, an escaped T& cannot intercept a later write.
// Structural mutation invalidates draft references/iterators. Different const
// snapshots may be read concurrently; a single draft requires serialization.
template<class T,std::size_t PageSize=128>
class SectionedVector {
    static_assert(PageSize>0&&PageSize<=128);
    static_assert(std::is_copy_constructible_v<T>&&std::is_default_constructible_v<T>);
public:
    using value_type=T;
    using size_type=std::size_t;
    using difference_type=std::ptrdiff_t;
    using reference=T&;
    using const_reference=const T&;
    static constexpr size_type page_size=PageSize;
    struct Page {
        std::array<std::optional<T>,PageSize> items;
        detail::ReclamationCursor valueCursor;
    };
    using PageOwner=std::shared_ptr<const Page>;
private:
    struct Slot {
        PageOwner owner;
        // Non-null only for a Page actually allocated mutable by this class.
        // SetPage may receive a genuinely const object: never cast it mutable.
        Page* draft{};
    };
    std::vector<Slot> pages_;
    using SparseDirectory=std::map<size_type,Slot>;
    // Actor leases retain only a few pages at potentially very large global
    // slot IDs. Dense builders keep their direct vector lookup unchanged.
    std::unique_ptr<SparseDirectory> sparsePages_;
    size_type size_{},live_{};
    static size_type CountPages(size_type size) noexcept {return size/PageSize+(size%PageSize!=0);}
    static bool ReclaimPage(Page& page,detail::ReclamationCursor& cursor,
        detail::ReclamationBudget& budget) noexcept {
        while(cursor.stage<PageSize) {
            auto& item=page.items[cursor.stage];
            if(item&&!SectionedValueCleanup<T>::Reclaim(*item,page.valueCursor,budget))return false;
            if(!budget.Take())return false;
            item.reset();page.valueCursor={};++cursor.stage;
        }
        return true;
    }
    template<class... Args> static Slot NewPage(Args&&... args) {
        auto page=MakeNavigationOwnedWithCleanup<Page>(&ReclaimPage,std::forward<Args>(args)...);
        auto* draft=page.get();return {std::move(page),draft};
    }
    const Slot* FindPage(size_type page) const noexcept {
        if(!sparsePages_)return page<pages_.size()?&pages_[page]:nullptr;
        const auto found=sparsePages_->find(page);
        return found==sparsePages_->end()?nullptr:&found->second;
    }
    Page& WritePage(size_type page) {
        if(sparsePages_) {
            const auto found=sparsePages_->find(page);
            if(found==sparsePages_->end()) {
                auto fresh=NewPage();auto* result=fresh.draft;
                sparsePages_->emplace(page,std::move(fresh));return *result;
            }
            auto& slot=found->second;
            if(!slot.draft||slot.owner.use_count()!=1)slot=NewPage(*slot.owner);
            return *slot.draft;
        }
        auto& slot=pages_[page];
        if(!slot.owner)slot=NewPage();
        else if(!slot.draft||slot.owner.use_count()!=1)slot=NewPage(*slot.owner);
        return *slot.draft;
    }
    static const T& EmptyValue() {static const T empty{};return empty;}
    size_type PageLive(size_type page,const PageOwner& owner) const noexcept {
        if(!owner)return 0;
        size_type count{};const auto limit=std::min(PageSize,size_-page*PageSize);
        for(size_type i=0;i<limit;++i)count+=owner->items[i].has_value();
        return count;
    }
    template<class Fn> void ForEachPage(Fn&& fn) const {
        if(sparsePages_)for(const auto& [page,slot]:*sparsePages_)fn(page,slot);
        else for(size_type page=0;page<pages_.size();++page)fn(page,pages_[page]);
    }
    size_type LastLiveExtent() const noexcept {
        const auto lastIn=[&](size_type page,const Slot& slot)->size_type {
            if(!slot.owner)return 0;
            auto limit=std::min(PageSize,size_-page*PageSize);
            while(limit)if(slot.owner->items[--limit])return page*PageSize+limit+1;
            return 0;
        };
        if(sparsePages_) {
            for(auto it=sparsePages_->rbegin();it!=sparsePages_->rend();++it)
                if(const auto last=lastIn(it->first,it->second))return last;
        } else for(auto page=pages_.size();page;) {
            --page;if(const auto last=lastIn(page,pages_[page]))return last;
        }
        return 0;
    }
public:
    template<bool Const> class Iterator {
        using Owner=std::conditional_t<Const,const SectionedVector,SectionedVector>;
        Owner* owner_{};size_type index_{};
        friend class SectionedVector;
        template<bool> friend class Iterator;
        Iterator(Owner* owner,size_type index):owner_(owner),index_(index){}
    public:
        using iterator_category=std::random_access_iterator_tag;
        using iterator_concept=std::random_access_iterator_tag;
        using value_type=T;
        using difference_type=std::ptrdiff_t;
        using reference=std::conditional_t<Const,const T&,T&>;
        using pointer=std::conditional_t<Const,const T*,T*>;
        Iterator()=default;
        template<bool Other> requires(Const&&!Other)
        Iterator(const Iterator<Other>& other):owner_(other.owner_),index_(other.index_){}
        reference operator*() const {return (*owner_)[index_];}
        pointer operator->() const {return std::addressof(operator*());}
        reference operator[](difference_type n) const {return *(*this+n);}
        Iterator& operator++(){++index_;return *this;}
        Iterator operator++(int){auto old=*this;++*this;return old;}
        Iterator& operator--(){--index_;return *this;}
        Iterator operator--(int){auto old=*this;--*this;return old;}
        Iterator& operator+=(difference_type n){index_=static_cast<size_type>(static_cast<difference_type>(index_)+n);return *this;}
        Iterator& operator-=(difference_type n){return *this+=-n;}
        friend Iterator operator+(Iterator i,difference_type n){return i+=n;}
        friend Iterator operator+(difference_type n,Iterator i){return i+=n;}
        friend Iterator operator-(Iterator i,difference_type n){return i-=n;}
        template<bool Other> difference_type operator-(const Iterator<Other>& other) const {
            assert(owner_==other.owner_);return static_cast<difference_type>(index_)-static_cast<difference_type>(other.index_);
        }
        template<bool Other> bool operator==(const Iterator<Other>& other) const noexcept {return owner_==other.owner_&&index_==other.index_;}
        template<bool Other> auto operator<=>(const Iterator<Other>& other) const noexcept {assert(owner_==other.owner_);return index_<=>other.index_;}
    };
    using iterator=Iterator<false>;
    using const_iterator=Iterator<true>;
    SectionedVector()=default;
    SectionedVector(const SectionedVector& other)
        :pages_(other.pages_),sparsePages_(other.sparsePages_?std::make_unique<SparseDirectory>(*other.sparsePages_):nullptr),
         size_(other.size_),live_(other.live_){}
    SectionedVector& operator=(const SectionedVector& other) {
        if(this!=&other){SectionedVector copied(other);swap(copied);}return *this;
    }
    SectionedVector(SectionedVector&& other) noexcept
        :pages_(std::move(other.pages_)),sparsePages_(std::move(other.sparsePages_)),
         size_(std::exchange(other.size_,0)),live_(std::exchange(other.live_,0)){other.pages_.clear();}
    SectionedVector& operator=(SectionedVector&& other) noexcept {
        if(this!=&other){SectionedVector moved(std::move(other));swap(moved);}return *this;
    }
    SectionedVector(std::initializer_list<T> values){assign(values);}
    explicit SectionedVector(size_type count){resize(count);}
    SectionedVector(size_type count,const T& value){assign(count,value);}
    template<std::input_iterator Input> SectionedVector(Input first,Input last){assign(first,last);}
    SectionedVector& operator=(std::initializer_list<T> values){assign(values);return *this;}
    size_type size() const noexcept{return size_;}
    bool empty() const noexcept{return !size_;}
    size_type capacity() const noexcept{return sparsePages_?size_:pages_.capacity()*PageSize;}
    void reserve(size_type count){if(!sparsePages_)pages_.reserve(CountPages(count));}
    // Select before importing any slots. reserve() is a no-op in sparse mode;
    // capacity() reports the logical extent rather than reserved placeholders.
    void EnableSparseDirectory() {
        if(sparsePages_)return;
        if(size_)throw std::logic_error("sparse directory requires empty storage");
        auto directory=std::make_unique<SparseDirectory>();
        std::vector<Slot>{}.swap(pages_);sparsePages_=std::move(directory);
    }
    bool UsesSparseDirectory() const noexcept{return bool(sparsePages_);}
    size_type DirectoryPageCount() const noexcept{return sparsePages_?sparsePages_->size():pages_.size();}
    size_type PageCount() const noexcept{return CountPages(size_);}
    PageOwner GetPage(size_type page) const {
        if(page>=PageCount())throw std::out_of_range("SectionedVector page");
        const auto* slot=FindPage(page);return slot?slot->owner:PageOwner{};
    }
    // Page operations address existing dense slots. Resize first to extend the
    // extent; extra entries in an imported final page stay outside that extent.
    void SetPage(size_type page,PageOwner owner) {
        if(page>=PageCount())throw std::out_of_range("SectionedVector page");
        if(sparsePages_) {
            const auto found=sparsePages_->find(page);
            if(found!=sparsePages_->end()) {
                live_-=PageLive(page,found->second.owner);
                if(owner){found->second={std::move(owner),nullptr};live_+=PageLive(page,found->second.owner);}
                else sparsePages_->erase(found);
            } else if(owner) {
                const auto added=PageLive(page,owner);
                sparsePages_->emplace(page,Slot{std::move(owner),nullptr});live_+=added;
            }
            return;
        }
        auto& slot=pages_.at(page);live_-=PageLive(page,slot.owner);
        slot={std::move(owner),nullptr};live_+=PageLive(page,slot.owner);
    }
    void DropPage(size_type page){SetPage(page,{});}
    bool EraseSlot(size_type index) {
        if(!Live(index))return false;
        WritePage(index/PageSize).items[index%PageSize].reset();--live_;return true;
    }
    // Reclamation must release shared owners rather than dereference a mutable
    // iterator (which would clone the payload just before throwing it away).
    bool RetireOnePage() noexcept {
        if(sparsePages_) {
            if(sparsePages_->empty()){const bool hadExtent=bool(size_);size_=live_=0;return hadExtent;}
            const auto last=std::prev(sparsePages_->end());live_-=PageLive(last->first,last->second.owner);
            sparsePages_->erase(last);
            size_=sparsePages_->empty()?0:std::min(size_,(sparsePages_->rbegin()->first+1)*PageSize);
            return true;
        }
        if(pages_.empty())return false;
        const auto last=pages_.size()-1;live_-=PageLive(last,pages_.back().owner);
        pages_.pop_back();size_=std::min(size_,last*PageSize);return true;
    }
    bool Live(size_type index) const noexcept {
        if(index>=size_)return false;
        const auto* slot=FindPage(index/PageSize);
        return slot&&slot->owner&&slot->owner->items[index%PageSize].has_value();
    }
    size_type LiveSize() const noexcept{return live_;}
    template<class Fn> void ForEachLive(Fn&& fn) const {
        ForEachPage([&](size_type page,const Slot& slot){if(const auto& owner=slot.owner) {
            const auto first=page*PageSize,limit=std::min(PageSize,size_-first);
            for(size_type item=0;item<limit;++item)if(owner->items[item])fn(first+item,*owner->items[item]);
        }});
    }
    const_reference operator[](size_type index) const {
        assert(index<size_);const auto* slot=FindPage(index/PageSize);
        return slot&&slot->owner&&slot->owner->items[index%PageSize] ? *slot->owner->items[index%PageSize] : EmptyValue();
    }
    reference operator[](size_type index) {
        assert(index<size_);auto& item=WritePage(index/PageSize).items[index%PageSize];
        if(!item){item.emplace();++live_;}return *item;
    }
    const_reference at(size_type index) const {if(index>=size_)throw std::out_of_range("SectionedVector slot");return (*this)[index];}
    reference at(size_type index){if(index>=size_)throw std::out_of_range("SectionedVector slot");return (*this)[index];}
    reference front(){return (*this)[0];} const_reference front() const{return (*this)[0];}
    reference back(){return (*this)[size_-1];} const_reference back() const{return (*this)[size_-1];}
    iterator begin() noexcept{return {this,0};} iterator end() noexcept{return {this,size_};}
    const_iterator begin() const noexcept{return {this,0};} const_iterator end() const noexcept{return {this,size_};}
    const_iterator cbegin() const noexcept{return begin();} const_iterator cend() const noexcept{return end();}
    template<class... Args> reference emplace_back(Args&&... args) {
        if(size_==std::numeric_limits<size_type>::max())throw std::length_error("SectionedVector extent");
        // Stage the value before COW in case an argument references this page.
        T value(std::forward<Args>(args)...);
        const auto page=size_/PageSize;
        const bool sparseNewPage=sparsePages_&&!FindPage(page);
        const bool appendPage=!sparsePages_&&page==pages_.size();
        if(appendPage)pages_.push_back(NewPage());
        try {
            auto& item=WritePage(size_/PageSize).items[size_%PageSize];
            item.emplace(std::move_if_noexcept(value));++size_;++live_;return *item;
        } catch(...) {
            if(appendPage)pages_.pop_back();
            if(sparseNewPage)sparsePages_->erase(page);
            throw;
        }
    }
    void push_back(const T& value){(void)emplace_back(value);}
    void push_back(T&& value){(void)emplace_back(std::move(value));}
    void pop_back() {
        assert(size_);const auto index=size_-1;
        if(Live(index)) {
            if(index%PageSize)WritePage(index/PageSize).items[index%PageSize].reset();
            --live_;
        }
        --size_;
        if(sparsePages_)sparsePages_->erase(sparsePages_->lower_bound(CountPages(size_)),sparsePages_->end());
        else pages_.resize(CountPages(size_));
    }
    void clear() noexcept{pages_.clear();if(sparsePages_)sparsePages_->clear();size_=live_=0;}
    void resize(size_type count) {if(count<size_)Shrink(count);else while(size_<count)emplace_back();}
    void resize(size_type count,const T& value) {
        if(count<size_)Shrink(count);else if(count>size_){T retained(value);while(size_<count)push_back(retained);}
    }
    void ResizeSparse(size_type count) {
        if(count<size_){Shrink(count);return;}
        if(count==size_)return;
        // Imported final pages can carry values outside the old slot extent.
        // Hide those values before exposing new holes. Sparse directories do
        // not allocate anything for gaps, including owner-table placeholders.
        const auto* tail=size_%PageSize?FindPage(size_/PageSize):nullptr;
        if(tail&&tail->owner) {
            const auto start=size_%PageSize;
            const auto& items=tail->owner->items;
            if(std::any_of(items.begin()+start,items.end(),[](const auto& item){return item.has_value();})) {
                auto& page=WritePage(size_/PageSize);
                for(size_type i=start;i<PageSize;++i)page.items[i].reset();
            }
        }
        if(!sparsePages_)pages_.resize(CountPages(count));
        size_=count;
    }
    void Trim(){const auto last=LastLiveExtent();if(last!=size_)Shrink(last);}
    void assign(size_type count,const T& value){SectionedVector next;if(sparsePages_)next.EnableSparseDirectory();next.reserve(count);while(next.size()<count)next.push_back(value);swap(next);}
    template<std::input_iterator Input> void assign(Input first,Input last){SectionedVector next;if(sparsePages_)next.EnableSparseDirectory();for(;first!=last;++first)next.emplace_back(*first);swap(next);}
    void assign(std::initializer_list<T> values){assign(values.begin(),values.end());}
    iterator insert(const_iterator position,const T& value){CheckEnd(position);const auto start=size_;push_back(value);return {this,start};}
    iterator insert(const_iterator position,T&& value){CheckEnd(position);const auto start=size_;push_back(std::move(value));return {this,start};}
    iterator insert(const_iterator position,size_type count,const T& value){CheckEnd(position);const auto start=size_;T retained(value);while(count--)push_back(retained);return {this,start};}
    template<std::input_iterator Input> iterator insert(const_iterator position,Input first,Input last){CheckEnd(position);const auto start=size_;for(;first!=last;++first)emplace_back(*first);return {this,start};}
    iterator insert(const_iterator position,std::initializer_list<T> values){return insert(position,values.begin(),values.end());}
    void swap(SectionedVector& other) noexcept {pages_.swap(other.pages_);sparsePages_.swap(other.sparsePages_);std::swap(size_,other.size_);std::swap(live_,other.live_);}
    friend void swap(SectionedVector& a,SectionedVector& b) noexcept{a.swap(b);}
    friend bool operator==(const SectionedVector& a,const SectionedVector& b) requires std::equality_comparable<T> {
        if(a.size_!=b.size_)return false;
        if(!a.sparsePages_&&!b.sparsePages_)return std::equal(a.begin(),a.end(),b.begin());
        bool equal=true;
        a.ForEachLive([&](auto index,const auto& value){if(equal&&!(value==b[index]))equal=false;});
        b.ForEachLive([&](auto index,const auto& value){if(equal&&!a.Live(index)&&!(value==SectionedVector::EmptyValue()))equal=false;});
        return equal;
    }
private:
    void CheckEnd(const_iterator position) const {if(position.owner_!=this||position.index_!=size_)throw std::invalid_argument("SectionedVector supports insertion at end only");}
    void Shrink(size_type count) {
        const auto retainedPages=CountPages(count);
        // Only a retained partial page requires detachment. Whole removed
        // pages release their owners directly to the bounded reclaimer.
        const auto* partial=count%PageSize?FindPage(count/PageSize):nullptr;
        if(partial&&partial->owner) {
            auto& page=WritePage(count/PageSize);
            for(size_type i=count%PageSize;i<PageSize;++i)page.items[i].reset();
        }
        if(sparsePages_)sparsePages_->erase(sparsePages_->lower_bound(retainedPages),sparsePages_->end());
        else pages_.resize(retainedPages);
        size_=count;live_=0;
        ForEachPage([&](size_type page,const Slot& slot){live_+=PageLive(page,slot.owner);});
    }
};

// Ordered lookup nodes are copied; payload records remain shared. As with the
// vector, published snapshots are const and draft aliases must not escape a
// copy/publication boundary. Iterating a mutable map requests writable records.
template<class Key,class T>
class SharedRecordMap {
public:
    using key_type=Key;using mapped_type=T;using value_type=std::pair<const Key,T>;
    using size_type=std::size_t;
private:
    struct Record {
        template<class... Args> explicit Record(Args&&... args):value(std::in_place,std::forward<Args>(args)...){ }
        Record(const Record&)=default;
        std::optional<value_type> value;
        detail::ReclamationCursor valueCursor;
    };
    using Store=std::map<Key,std::shared_ptr<Record>>;
    Store records_;
    static bool ReclaimRecord(Record& record,detail::ReclamationCursor&,detail::ReclamationBudget& budget) noexcept {
        if(record.value&&!SectionedValueCleanup<T>::Reclaim(record.value->second,record.valueCursor,budget))return false;
        if(!budget.Take())return false;record.value.reset();return true;
    }
    template<class... Args> static auto NewRecord(Args&&... args) {return MakeNavigationOwnedWithCleanup<Record>(&ReclaimRecord,std::forward<Args>(args)...);}
    static value_type& Writable(typename Store::iterator entry) {
        if(entry->second.use_count()!=1)entry->second=NewRecord(std::as_const(*entry->second));
        return *entry->second->value;
    }
public:
    template<bool Const> class Iterator {
        using Base=std::conditional_t<Const,typename Store::const_iterator,typename Store::iterator>;
        Base iterator_;
        friend class SharedRecordMap;
        template<bool> friend class Iterator;
        explicit Iterator(Base iterator):iterator_(iterator){}
    public:
        using iterator_category=std::bidirectional_iterator_tag;
        using iterator_concept=std::bidirectional_iterator_tag;
        using value_type=typename SharedRecordMap::value_type;
        using difference_type=std::ptrdiff_t;
        using reference=std::conditional_t<Const,const value_type&,value_type&>;
        using pointer=std::conditional_t<Const,const value_type*,value_type*>;
        Iterator()=default;
        template<bool Other> requires(Const&&!Other)
        Iterator(const Iterator<Other>& other):iterator_(other.iterator_){}
        reference operator*() const {if constexpr(Const)return *iterator_->second->value;else return Writable(iterator_);}
        pointer operator->() const {return std::addressof(operator*());}
        Iterator& operator++(){++iterator_;return *this;} Iterator operator++(int){auto old=*this;++*this;return old;}
        Iterator& operator--(){--iterator_;return *this;} Iterator operator--(int){auto old=*this;--*this;return old;}
        template<bool Other> bool operator==(const Iterator<Other>& other) const{return iterator_==other.iterator_;}
    };
    using iterator=Iterator<false>;using const_iterator=Iterator<true>;
    SharedRecordMap()=default;
    SharedRecordMap(const SharedRecordMap&)=default;SharedRecordMap& operator=(const SharedRecordMap&)=default;
    SharedRecordMap(SharedRecordMap&&)=default;SharedRecordMap& operator=(SharedRecordMap&&)=default;
    size_type size() const noexcept{return records_.size();}bool empty() const noexcept{return records_.empty();}
    void reserve(size_type) noexcept{} // Ordered lookup nodes have no bucket reservation.
    iterator begin(){return iterator(records_.begin());}iterator end(){return iterator(records_.end());}
    const_iterator begin() const{return const_iterator(records_.begin());}const_iterator end() const{return const_iterator(records_.end());}
    const_iterator cbegin() const{return begin();}const_iterator cend() const{return end();}
    iterator find(const Key& key){return iterator(records_.find(key));}const_iterator find(const Key& key) const{return const_iterator(records_.find(key));}
    bool contains(const Key& key) const{return records_.contains(key);}
    const T& at(const Key& key) const{return records_.at(key)->value->second;}
    T& at(const Key& key){auto found=records_.find(key);if(found==records_.end())throw std::out_of_range("SharedRecordMap key");return Writable(found).second;}
    template<class... Args> std::pair<iterator,bool> emplace(Args&&... args) {
        auto record=NewRecord(std::forward<Args>(args)...);
        auto [entry,inserted]=records_.emplace(record->value->first,record);return {iterator(entry),inserted};
    }
    template<class... Args> std::pair<iterator,bool> try_emplace(const Key& key,Args&&... args) {
        if(auto found=records_.find(key);found!=records_.end())return {iterator(found),false};
        return emplace(std::piecewise_construct,std::forward_as_tuple(key),std::forward_as_tuple(std::forward<Args>(args)...));
    }
    T& operator[](const Key& key){return try_emplace(key).first->second;}
    size_type erase(const Key& key){return records_.erase(key);}
    iterator erase(const_iterator position){return iterator(records_.erase(position.iterator_));}
    iterator erase(iterator position){return iterator(records_.erase(position.iterator_));}
    bool ShareRecordFrom(const SharedRecordMap& other,const Key& key) {
        const auto found=other.records_.find(key);if(found==other.records_.end())return false;
        records_.insert_or_assign(key,found->second);return true;
    }
    std::shared_ptr<const void> RecordOwner(const Key& key) const {
        const auto found=records_.find(key);return found==records_.end()?std::shared_ptr<const void>{}:found->second;
    }
    bool RetireOneRecord() noexcept {
        if(records_.empty())return false;records_.erase(records_.begin());return true;
    }
    void clear() noexcept{records_.clear();}
    void swap(SharedRecordMap& other) noexcept(noexcept(records_.swap(other.records_))){records_.swap(other.records_);}
    friend void swap(SharedRecordMap& a,SharedRecordMap& b) noexcept(noexcept(a.swap(b))){a.swap(b);}
    friend bool operator==(const SharedRecordMap& a,const SharedRecordMap& b)
        requires(std::equality_comparable<Key>&&std::equality_comparable<T>) {
        return a.size()==b.size()&&std::equal(a.begin(),a.end(),b.begin());
    }
};

} // namespace wo_infrastructure::traffic
